using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DnCheck;

/// <summary>Turns usage into findings. Rule names follow JetBrains InspectCode, so results can be compared one to one.</summary>
internal static class DeadCode
{
    // Attributes that mean "something outside this code calls it".
    private static readonly HashSet<string> ImplicitUse = new(StringComparer.Ordinal)
    {
        "FactAttribute", "TheoryAttribute", "CollectionDefinitionAttribute", "ModuleInitializerAttribute", "UsedImplicitlyAttribute",
        "PublicAPIAttribute", "MeansImplicitUseAttribute", "JsonConstructorAttribute", "DiagnosticAnalyzerAttribute", "GeneratorAttribute",
        "ExportCodeFixProviderAttribute", "ApiControllerAttribute", "HttpGetAttribute", "HttpPostAttribute", "HttpPutAttribute",
        "HttpDeleteAttribute", "HttpPatchAttribute", "UnmanagedCallersOnlyAttribute", "JSInvokableAttribute", "BenchmarkAttribute",
        "DbContextAttribute", "MigrationAttribute", "CollectionBuilderAttribute", InterpolatedStringHandler,
        // MSTest and NUnit. Attributes derived from these count as well.
        "TestMethodAttribute", "TestInitializeAttribute", "TestCleanupAttribute", "ClassInitializeAttribute", "ClassCleanupAttribute",
        "AssemblyInitializeAttribute", "AssemblyCleanupAttribute", "TestAttribute", "TestCaseAttribute", "TestCaseSourceAttribute",
        "SetUpAttribute", "TearDownAttribute", "OneTimeSetUpAttribute", "OneTimeTearDownAttribute",
    };

    private const string InterpolatedStringHandler = "InterpolatedStringHandlerAttribute";

    public static List<Finding> Report(string root, List<LoadedProject> projects, Usage usage, Scope scope, bool productionOnly)
    {
        var pass = productionOnly ? "dead-code/production" : "dead-code/all";
        var chosen = productionOnly ? projects.Where(p => !p.IsTest).ToList() : projects;
        var findings = new List<Finding>();
        var context = new Context(usage, productionOnly, chosen);
        foreach (var project in chosen)
        {
            foreach (var type in Types(project.Compilation.Assembly.GlobalNamespace))
            {
                foreach (var (rule, symbol, message) in context.Check(type)) Add(rule, symbol, message);
            }
        }
        foreach (var (symbol, isTest) in usage.Inner)
        {
            if (productionOnly && isTest) continue;
            foreach (var (rule, inner, message) in context.CheckInner(symbol)) Add(rule, inner, message);
        }
        return findings;

        void Add(string rule, ISymbol symbol, string message)
        {
            if (symbol.Locations.FirstOrDefault(l => l.IsInSource && !Workspace.IsGenerated(l.SourceTree!.FilePath, scope)) is not { } place) return;
            var line = place.GetLineSpan().StartLinePosition.Line;
            if (Suppressed(place.SourceTree!, line, rule)) return;
            findings.Add(new Finding(pass, rule, Path.GetRelativePath(root, place.SourceTree!.FilePath).Replace('\\', '/'), line + 1, message));
        }
    }

    // Honours the comments the old tool honours: `// ReSharper disable [once] Rule`, for the next line or until `// ReSharper restore Rule`.
    private static bool Suppressed(SyntaxTree tree, int line, string rule)
    {
        var text = tree.GetText();
        var off = false;
        for (var i = 0; i <= line; i++)
        {
            var current = text.Lines[i].ToString();
            var at = current.IndexOf(Comment, StringComparison.Ordinal);
            if (at < 0) continue;
            var words = current[(at + Comment.Length)..].Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2 || !(words.Contains("All") || words.Contains(rule))) continue;
            if (words[0] == "restore") off = false;
            else if (words[0] == "disable" && words[1] != "once") off = true;
            else if (words[0] == "disable" && i >= line - 1) return true;
        }
        return off;
    }

    private const string Comment = "// ReSharper ";

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol container)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamespaceSymbol space)
            {
                foreach (var type in Types(space)) yield return type;
            }
            else if (member is INamedTypeSymbol type)
            {
                yield return type;
                foreach (var nested in Types(type)) yield return nested;
            }
        }
    }

    private sealed class Context
    {
        private readonly Usage usage;
        private readonly bool productionOnly;
        private readonly HashSet<Key> overridden = [];
        private readonly HashSet<Key> created = [];
        private readonly HashSet<Key> viaInterface = [];
        private readonly Dictionary<Key, List<ISymbol>> implementations = [];

        public Context(Usage usage, bool productionOnly, List<LoadedProject> projects)
        {
            this.usage = usage;
            this.productionOnly = productionOnly;
            foreach (var type in projects.SelectMany(p => Types(p.Compilation.Assembly.GlobalNamespace)))
            {
                if (this.Has(type, Use.Create))
                {
                    for (var b = type; b is not null; b = b.BaseType) this.created.Add(Key.Of(b));
                }
                foreach (var member in type.GetMembers())
                {
                    if (Overridden(member) is { } basis) this.Implements(basis, member);
                }
                foreach (var contract in type.AllInterfaces)
                {
                    foreach (var member in contract.GetMembers())
                    {
                        if (type.FindImplementationForInterfaceMember(member) is not { } implementation) continue;
                        this.Implements(member, implementation);
                        this.viaInterface.Add(Key.Of(implementation));
                    }
                }
            }
        }

        private void Implements(ISymbol contract, ISymbol implementation)
        {
            var key = Key.Of(contract);
            this.overridden.Add(key);
            if (!this.implementations.TryGetValue(key, out var list)) this.implementations[key] = list = [];
            list.Add(implementation);
        }

        // Every member that can run when this one is called.
        private IEnumerable<ISymbol> Bodies(ISymbol member)
        {
            yield return member;
            if (!this.implementations.TryGetValue(Key.Of(member), out var list)) yield break;
            foreach (var body in list.SelectMany(this.Bodies)) yield return body;
        }

        private (string, ISymbol, string) NeverUsed(ISymbol member, string scope, string kind) =>
            this.Bodies(member).Skip(1).Any(b => this.Of(b) != Use.None)
                ? ($"UnusedMemberInSuper.{scope}", member, $"{kind} '{member.Name}' is only used through its implementations")
                : ($"UnusedMember.{scope}", member, $"{kind} '{member.Name}' is never used");

        private IEnumerable<(string, ISymbol, string)> CheckParameters(IMethodSymbol method, string scope)
        {
            var bodies = this.Bodies(method).OfType<IMethodSymbol>().ToList();
            var withBody = bodies.Where(b => !b.IsAbstract && !b.IsExtern && !b.IsPartialDefinition && b.DeclaringSyntaxReferences.Length > 0).ToList();
            if (withBody.Count == 0) yield break;
            foreach (var parameter in method.Parameters)
            {
                if (parameter.Name.Trim('_').Length == 0 || parameter.IsDiscard) continue;
                if (withBody.All(b => b.Parameters.Length > parameter.Ordinal && (this.Of(b.Parameters[parameter.Ordinal]) & (Use.Read | Use.Write)) == 0))
                    yield return ($"UnusedParameter.{scope}", parameter, $"Parameter '{parameter.Name}' is never used");
            }
        }

        public IEnumerable<(string Rule, ISymbol Symbol, string Message)> CheckInner(ISymbol symbol)
        {
            var used = this.Of(symbol);
            if (symbol is ILocalSymbol local)
            {
                if (local.Name.Trim('_').Length == 0) yield break;
                if (used == Use.None) yield return ("UnusedVariable", local, $"Local variable '{local.Name}' is never used");
                else if ((used & Use.Read) == 0) yield return ("NotAccessedVariable", local, $"Local variable '{local.Name}' is assigned but never read");
            }
            else if (symbol is IParameterSymbol { Name: var name } lambda)
            {
                if (used == Use.None && name.Trim('_').Length > 0) yield return ("UnusedParameter.Local", lambda, $"Lambda parameter '{name}' is never used");
            }
            else if (symbol is IMethodSymbol method)
            {
                if (used == Use.None)
                {
                    yield return ("UnusedLocalFunction", method, $"Local function '{method.Name}' is never used");
                    yield break;
                }
                if (ReturnIgnored(method, used)) yield return ("UnusedLocalFunctionReturnValue", method, $"Return value of '{method.Name}' is never used");
                foreach (var finding in this.CheckParameters(method, "Local")) yield return finding;
            }
        }

        private static bool ReturnIgnored(IMethodSymbol method, Use used) =>
            !method.ReturnsVoid && !IsPlainTask(method.ReturnType) && (used & Use.Call) != 0 && (used & Use.ResultUsed) == 0
            && ((used & Use.AwaitDiscarded) == 0 || method.IsAsync);

        private Use Of(ISymbol symbol) => this.usage.Of(symbol, this.productionOnly);

        private bool Has(ISymbol symbol, Use use) => (this.Of(symbol) & use) != 0;

        public IEnumerable<(string Rule, ISymbol Symbol, string Message)> Check(INamedTypeSymbol type)
        {
            // An extension block has no name and no use of its own, only its members do.
            if (type is { Name.Length: 0, IsImplicitlyDeclared: false })
            {
                foreach (var finding in type.GetMembers().Where(m => !m.IsImplicitlyDeclared).SelectMany(m => this.CheckMember(type, m, []))) yield return finding;
            }
            if (type.IsImplicitlyDeclared || type.Name.Length == 0) yield break;
            var isFramework = Implicit(type);
            var scope = Scope(type);
            var isTestClass = type.GetMembers().Any(Implicit);
            var isEntry = type.GetMembers().Any(IsMain);
            if ((this.Of(type) & ~Use.Create) == Use.None && !isTestClass && !isEntry && !isFramework)
                yield return ($"UnusedType.{scope}", type, $"Type '{type.Name}' is never used");
            else
            if (type is { TypeKind: TypeKind.Class, IsStatic: false, IsAbstract: false } && !this.created.Contains(Key.Of(type)) && !isTestClass && !isEntry && !isFramework)
                yield return ($"ClassNeverInstantiated.{scope}", type, $"Class '{type.Name}' is never instantiated");

            foreach (var parameter in type.TypeParameters)
            {
                if (this.Of(parameter) == Use.None) yield return ("UnusedTypeParameter", parameter, $"Type parameter '{parameter.Name}' is never used");
            }

            var positional = type.IsRecord ? type.InstanceConstructors.SelectMany(c => c.Parameters).Select(p => p.Locations.FirstOrDefault()).ToHashSet() : [];
            foreach (var member in type.GetMembers())
            {
                if (member is INamedTypeSymbol || (member.IsImplicitlyDeclared && member is not IPropertySymbol)) continue;
                // A framework calls the public methods of such a type itself.
                if (isFramework && member is IMethodSymbol { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public }) continue;
                foreach (var finding in this.CheckMember(type, member, positional)) yield return finding;
            }
        }

        private IEnumerable<(string, ISymbol, string)> CheckMember(INamedTypeSymbol type, ISymbol member, HashSet<Location?> positional)
        {
            if (Implicit(member) || IsMain(member)) yield break;
            var scope = Scope(member);
            var isContract = this.viaInterface.Contains(Key.Of(member)) || Overridden(member) is not null;
            var isBase = this.overridden.Contains(Key.Of(member));
            var used = this.Of(member);

            switch (member)
            {
                case IMethodSymbol method:
                    if (type.IsRecord && method.Name == "PrintMembers") yield break;
                    if (method.MethodKind is not (MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion or MethodKind.Constructor)) yield break;
                    if (method.MethodKind == MethodKind.Constructor)
                    {
                        if (used == Use.None && !type.IsRecord && !type.GetMembers().Any(Implicit)
                            && type.InstanceConstructors.Any(c => this.Of(c) != Use.None))
                            yield return ($"UnusedMember.{scope}", method, $"Constructor '{type.Name}' is never used");
                        // The compiler dictates what a string handler's constructor takes.
                        if (!type.IsRecord && !type.GetAttributes().Any(a => a.AttributeClass?.Name == InterpolatedStringHandler))
                        {
                            foreach (var finding in this.CheckParameters(method, "Local")) yield return finding;
                        }
                        break;
                    }
                    if (used == Use.None && !isContract)
                    {
                        yield return this.NeverUsed(method, scope, "Method");
                        foreach (var finding in this.CheckParameters(method, scope)) yield return finding;
                        yield break;
                    }
                    if (!isContract && !isBase && method.MethodKind == MethodKind.Ordinary && ReturnIgnored(method, used))
                        yield return ($"UnusedMethodReturnValue.{scope}", method, $"Return value of '{method.Name}' is never used");
                    if (!isContract)
                    {
                        foreach (var finding in this.CheckParameters(method, scope)) yield return finding;
                    }
                    foreach (var parameter in method.TypeParameters)
                    {
                        if (this.Of(parameter) == Use.None && !isContract) yield return ("UnusedTypeParameter", parameter, $"Type parameter '{parameter.Name}' is never used");
                    }
                    break;

                case IPropertySymbol property:
                    if (property.IsImplicitlyDeclared && !positional.Contains(property.Locations.FirstOrDefault())) yield break;
                    if (isContract) yield break;
                    if (positional.Contains(property.Locations.FirstOrDefault()))
                    {
                        if ((used & Use.Read) == 0) yield return ($"NotAccessedPositionalProperty.{scope}", property, $"Positional property '{property.Name}' is never read");
                        yield break;
                    }
                    if (used == Use.None)
                    {
                        yield return this.NeverUsed(property, scope, "Property");
                        yield break;
                    }
                    if (isBase || !IsAuto(property)) yield break;
                    if ((used & Use.Read) == 0 && property.GetMethod is not null)
                        yield return ($"UnusedAutoPropertyAccessor.{scope}", property, $"Getter of '{property.Name}' is never used");
                    if ((used & Use.Write) == 0 && property.SetMethod is not null && !HasInitializer(property))
                        yield return ($"UnusedAutoPropertyAccessor.{scope}", property, $"Setter of '{property.Name}' is never used");
                    break;

                case IFieldSymbol field:
                    if (field.ContainingType.TypeKind == TypeKind.Enum)
                    {
                        if (used == Use.None) yield return ($"UnusedMember.{scope}", field, $"Enum member '{field.Name}' is never used");
                        yield break;
                    }
                    if (used == Use.None) yield return ($"UnusedMember.{scope}", field, $"Field '{field.Name}' is never used");
                    else if ((used & Use.Read) == 0) yield return ($"NotAccessedField.{scope}", field, $"Field '{field.Name}' is assigned but never read");
                    else if ((used & Use.Write) == 0 && !field.IsConst && !HasInitializer(field)) yield return ($"UnassignedField.{scope}", field, $"Field '{field.Name}' is never assigned");
                    break;

                case IEventSymbol @event:
                    if (isContract) yield break;
                    if ((used & Use.Subscribe) == 0) yield return ($"EventNeverSubscribedTo.{scope}", @event, $"Event '{@event.Name}' is never subscribed to");
                    break;
            }
        }

        private static ISymbol? Overridden(ISymbol member) => member switch
        {
            IMethodSymbol m => m.OverriddenMethod,
            IPropertySymbol p => p.OverriddenProperty,
            IEventSymbol e => e.OverriddenEvent,
            _ => null,
        };

        private static bool IsAuto(IPropertySymbol property) =>
            property.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<PropertyDeclarationSyntax>()
                .Any(p => p.ExpressionBody is null && p.AccessorList is { } list && list.Accessors.All(a => a.Body is null && a.ExpressionBody is null));

        private static bool HasInitializer(ISymbol symbol) => symbol.DeclaringSyntaxReferences.Select(r => r.GetSyntax())
            .Any(s => s is VariableDeclaratorSyntax { Initializer: not null } or PropertyDeclarationSyntax { Initializer: not null });

        private static bool IsPlainTask(ITypeSymbol type) => type is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" };

        private static bool IsMain(ISymbol member) => member is IMethodSymbol { IsStatic: true, Name: WellKnownMemberNames.EntryPointMethodName or WellKnownMemberNames.TopLevelStatementsEntryPointMethodName };

        private static bool Implicit(ISymbol symbol) => symbol.GetAttributes().Any(a =>
        {
            for (var type = a.AttributeClass; type is not null; type = type.BaseType)
            {
                if (ImplicitUse.Contains(type.Name) || type.GetAttributes().Any(m => m.AttributeClass?.Name == "MeansImplicitUseAttribute")) return true;
            }
            return false;
        });

        private static string Scope(ISymbol symbol)
        {
            for (var s = symbol; s is not null and not INamespaceSymbol; s = s.ContainingSymbol)
            {
                if (s.DeclaredAccessibility == Accessibility.Private) return "Local";
            }
            return "Global";
        }
    }
}
