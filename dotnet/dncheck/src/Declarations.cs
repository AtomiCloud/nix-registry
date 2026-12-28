using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DnCheck;

/// <summary>Writes down what a project declares, with all that the rules ask about it.</summary>
internal sealed class Declarations(Compilation compilation, Names names, Func<string, bool> isGenerated)
{
    // Attributes that mean "something outside this code calls it".
    private static readonly HashSet<string> OutsideUse = new(StringComparer.Ordinal)
    {
        "FactAttribute", "TheoryAttribute", "CollectionDefinitionAttribute", "ModuleInitializerAttribute", "UsedImplicitlyAttribute",
        "PublicAPIAttribute", "MeansImplicitUseAttribute", "JsonConstructorAttribute", "DiagnosticAnalyzerAttribute", "GeneratorAttribute",
        "ExportCodeFixProviderAttribute", "HttpGetAttribute", "HttpPostAttribute", "HttpPutAttribute",
        "HttpDeleteAttribute", "HttpPatchAttribute", "HttpMethodAttribute", "AcceptVerbsAttribute", "UnmanagedCallersOnlyAttribute", "JSInvokableAttribute", "BenchmarkAttribute",
        "DbContextAttribute", "MigrationAttribute", "CollectionBuilderAttribute", InterpolatedStringHandler,
        // MSTest and NUnit. Attributes derived from these count as well.
        "TestMethodAttribute", "TestInitializeAttribute", "TestCleanupAttribute", "ClassInitializeAttribute", "ClassCleanupAttribute",
        "AssemblyInitializeAttribute", "AssemblyCleanupAttribute", "TestAttribute", "TestCaseAttribute", "TestCaseSourceAttribute",
        "SetUpAttribute", "TearDownAttribute", "OneTimeSetUpAttribute", "OneTimeTearDownAttribute",
        // Called by a serializer.
        "OnSerializingAttribute", "OnSerializedAttribute", "OnDeserializingAttribute", "OnDeserializedAttribute",
    };

    private const string InterpolatedStringHandler = "InterpolatedStringHandlerAttribute";

    private readonly Libraries libraries = new(compilation, names);

    // A static Main is just a method when the program starts elsewhere.
    private readonly IMethodSymbol? entry = compilation.GetEntryPoint(CancellationToken.None);

    public List<TypeSheet> Types() => [.. All(compilation.Assembly.GlobalNamespace).AsParallel().AsOrdered()
        .Where(t => !t.IsImplicitlyDeclared).Select(this.Type)];

    private static IEnumerable<INamedTypeSymbol> All(INamespaceOrTypeSymbol container)
    {
        foreach (var member in container.GetMembers())
        {
            if (member is INamedTypeSymbol type) yield return type;
            if (member is not INamespaceOrTypeSymbol inner) continue;
            foreach (var nested in All(inner)) yield return nested;
        }
    }

    private TypeSheet Type(INamedTypeSymbol type)
    {
        // An extension block has no name and no use of its own, only its members do.
        var kind = type.Name.Length == 0 ? Kind.Extension : Kind.Type;
        var self = new Member(kind, names.Of(type)!, type.Name, this.About(type), this.At(type), null, [], this.Parameters(type.TypeParameters));

        var contracts = new List<(string, string)>();
        foreach (var contract in type.AllInterfaces.SelectMany(i => i.GetMembers()))
        {
            // An interface can have the code itself.
            if (type.FindImplementationForInterfaceMember(contract) is { } implementation && names.Of(implementation) is { } body && names.Of(contract) is var asked && asked != body) contracts.Add((asked ?? "", body));
        }
        // An interface can make a member abstract again. No type gets that one as its implementation.
        foreach (var member in type.TypeKind == TypeKind.Interface ? type.GetMembers() : [])
        {
            foreach (var contract in Explicit(member))
            {
                if (names.Of(member) is { } body && !contracts.Exists(c => c.Item2 == body)) contracts.Add((names.Of(contract) ?? "", body));
            }
        }

        var positional = type.IsRecord ? type.InstanceConstructors.SelectMany(c => c.Parameters).Select(p => p.Locations.FirstOrDefault()).ToHashSet() : [];
        var members = new List<Member>();
        foreach (var member in type.GetMembers())
        {
            if (member is INamedTypeSymbol) continue;
            var isPositional = member is IPropertySymbol && positional.Contains(member.Locations.FirstOrDefault());
            if (member.IsImplicitlyDeclared && !isPositional) continue;
            if (this.Of(member) is { } known) members.Add(isPositional ? known with { Is = known.Is | Is.Positional } : known);
        }
        return new TypeSheet(
            self,
            type.BaseType is { } parent ? names.Of(parent) : null,
            [.. type.InstanceConstructors.Select(names.Of).OfType<string>()],
            contracts,
            [.. ScannedAs(type)],
            members);
    }

    // Under what a library that goes through this assembly would create the class.
    private IEnumerable<string> ScannedAs(INamedTypeSymbol type)
    {
        if (type is not { TypeKind: TypeKind.Class, IsAbstract: false, IsGenericType: false }) yield break;
        var isExported = true;
        for (var t = type; t is not null; t = t.ContainingType) isExported &= t.DeclaredAccessibility == Accessibility.Public;
        if (type.AllInterfaces.Any(i => i.Name == Frameworks.Configuration) && type.InstanceConstructors.Any(c => c.Parameters.IsEmpty)) yield return Frameworks.Configuration;
        if (type.AllInterfaces.Any(i => i.Name == Frameworks.Validator)) yield return isExported ? Frameworks.Validator : Frameworks.InternalValidator;
        var bases = new List<INamedTypeSymbol>(type.AllInterfaces);
        for (var t = type.BaseType; t is not null; t = t.BaseType) bases.Add(t);
        foreach (var library in bases.Select(b => b.ContainingAssembly).Where(this.libraries.IsPackage).Select(a => a.Name).Distinct()) yield return library;
    }

    public Member? Of(ISymbol symbol)
    {
        if (names.Of(symbol) is not { } id) return null;
        var place = this.At(symbol);
        var about = this.About(symbol);
        switch (symbol)
        {
            case ILocalSymbol: return new(Kind.Local, id, symbol.Name, about, place, null, [], []);
            case IParameterSymbol: return new(Kind.LambdaParameter, id, symbol.Name, about, place, null, [], []);
            case IFieldSymbol field:
                if (field.IsConst) about |= Is.Const;
                if (HasInitializer(field)) about |= Is.Initialized;
                return new(field.ContainingType.TypeKind == TypeKind.Enum ? Kind.EnumMember : Kind.Field, id, field.Name, about, place, null, [], []);
            case IEventSymbol e: return new(Kind.Event, id, e.Name, about | Overriding(e.OverriddenEvent), place, this.Name(e.OverriddenEvent), [], []);
            case IPropertySymbol property:
                if (IsAuto(property)) about |= Is.Auto;
                if (property.GetMethod is not null) about |= Is.Getter;
                if (property.SetMethod is not null) about |= Is.Setter;
                if (HasInitializer(property)) about |= Is.Initialized;
                var accessors = Accessors(property);
                var written = property.IsIndexer ? (IPropertySymbol?)WrittenProperty?.GetValue(property) ?? property : property;
                if (Accessors(written).Exists(a => a.Syntax is ArrowExpressionClauseSyntax or AccessorDeclarationSyntax { Body: not null } or AccessorDeclarationSyntax { ExpressionBody: not null })) about |= Is.Body;
                return new(Kind.Property, id, property.Name, about | Overriding(property.OverriddenProperty), place, this.Name(property.OverriddenProperty), this.Parameters(written.Parameters), [])
                {
                    Accessors = [.. accessors.Where(a => !about.HasFlag(Is.Auto) && a.Syntax is AccessorDeclarationSyntax).Select(a => new Member(Kind.Method, "", ((AccessorDeclarationSyntax)a.Syntax!).Keyword.ValueText, this.About(a.Symbol), this.At(a.Symbol), null, [], []))],
                };
            case IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } nameless: return new(Kind.Signature, id, "delegate", about, place, null, this.Parameters(nameless.Parameters), []);
            case IMethodSymbol method:
                Kind? kind = method.MethodKind switch
                {
                    MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation => Kind.Method,
                    MethodKind.UserDefinedOperator or MethodKind.Conversion => Kind.Operator,
                    MethodKind.Constructor => Kind.Constructor,
                    MethodKind.LocalFunction => Kind.LocalFunction,
                    _ => null,
                };
                if (kind is null) return null;
                if (!method.ReturnsVoid && method.ReturnType is not INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" }) about |= Is.ReturnsValue;
                if (method.IsAsync) about |= Is.Async;
                var body = method.PartialImplementationPart ?? method;
                if (body is { IsAbstract: false, IsExtern: false, IsPartialDefinition: false, DeclaringSyntaxReferences.Length: > 0 }) about |= Is.Body;
                if (!ReferenceEquals(body, method)) about |= Is.Partial;
                return new(kind.Value, id, method.Name, about | Overriding(method.OverriddenMethod), place, this.Name(method.OverriddenMethod), this.Parameters(body.Parameters), this.Parameters(method.TypeParameters))
                {
                    Parts = method.MethodKind == MethodKind.Ordinary && Names.Tuple(method) is { } tuple ? [.. tuple.TupleElements.Select((e, i) => new Parameter(Names.Part(id, i), e.Name, this.At(e)))] : [],
                };
            default: return null;
        }
    }

    private string? Name(ISymbol? symbol) => symbol is null ? null : names.Of(symbol);

    private static IEnumerable<ISymbol> Explicit(ISymbol member) => member switch
    {
        IMethodSymbol method => method.ExplicitInterfaceImplementations,
        IPropertySymbol property => property.ExplicitInterfaceImplementations,
        IEventSymbol e => e.ExplicitInterfaceImplementations,
        _ => [],
    };

    private static Is Overriding(ISymbol? basis) => basis is null ? Is.None : Is.Override;

    private List<Parameter> Parameters(IEnumerable<ISymbol> parameters) => [.. parameters.Select(p => new Parameter(names.Of(p)!, p is IParameterSymbol { IsDiscard: true } ? "_" : p.Name, this.At(p)))];

    private Place At(ISymbol symbol) => symbol.Locations.FirstOrDefault(l => l.IsInSource && !isGenerated(l.SourceTree!.FilePath)) is { } place
        ? new(place.SourceTree!.FilePath, place.GetLineSpan().StartLinePosition.Line + 1, place.SourceSpan.Start)
        : symbol.Locations.Where(l => l.IsInSource).Select(l => (l.SourceSpan.Start, Line: l.GetMappedLineSpan())).FirstOrDefault(l => l.Line.HasMappedPath && Web.IsPage(l.Line.Path)) is { Line.Path: { } page } written
        // Each page has its own copy of what an import file injects, and only the place in the page itself is the same for all.
        ? new(page, written.Line.StartLinePosition.Line + 1, (written.Line.StartLinePosition.Line << 12) + Math.Min(written.Line.StartLinePosition.Character, 4095))
        : new(null, 0, 0);

    private Is About(ISymbol symbol)
    {
        var about = Is.None;
        for (var s = symbol; s is not null and not INamespaceSymbol; s = s.ContainingSymbol)
        {
            if (s.DeclaredAccessibility == Accessibility.Private) about |= Is.Private;
        }
        if (symbol.DeclaredAccessibility == Accessibility.Public) about |= Is.Public;
        if (symbol.IsStatic) about |= Is.Static;
        if (symbol.GetAttributes().Any(a => IsOutsideUse(a) || a.AttributeClass?.Name == "JsonIncludeAttribute") || IsNamedByType(symbol)) about |= Is.Outside;
        if (SymbolEqualityComparer.Default.Equals(symbol, this.entry)) about |= Is.Entry;
        if (symbol is not INamedTypeSymbol type) return about;
        if (type.GetMembers().Any(m => SymbolEqualityComparer.Default.Equals(m, this.entry))) about |= Is.Entry;
        if (type.GetMembers().Any(m => m.GetAttributes().Any(IsOutsideUse))) about |= Is.Host;
        if (type.IsRecord) about |= Is.Record;
        if (type is { TypeKind: TypeKind.Class, IsStatic: false, IsAbstract: false }) about |= Is.Creatable;
        if (about.HasFlag(Is.Creatable) && type.AllInterfaces.Any(names.IsOurs)) about |= Is.Service;
        if (type.GetAttributes().Any(a => a.AttributeClass?.Name == InterpolatedStringHandler)) about |= Is.StringHandler;
        return about;
    }

    // What an attribute of the type says about its members: where its fields lie in memory, and what a debugger shows.
    private static bool IsNamedByType(ISymbol member) => member is { ContainingType: { } type, IsStatic: false } and not INamedTypeSymbol && type.GetAttributes().Any(a => a.AttributeClass?.Name switch
    {
        "InlineArrayAttribute" => member is IFieldSymbol,
        // Windows calls these by their number.
        "ComImportAttribute" or "GeneratedComInterfaceAttribute" => type.TypeKind == TypeKind.Interface,
        // Unless the layout is left to .NET.
        "StructLayoutAttribute" => member is IFieldSymbol && a.ConstructorArguments is [{ Value: not 3 }],
        "DebuggerDisplayAttribute" => a.ConstructorArguments is [{ Value: string text }] && Regex.Matches(text, @"\{([^}]*)\}").Any(m => Regex.IsMatch(m.Groups[1].Value, $@"\b{Regex.Escape(member.Name)}\b")),
        _ => false,
    });

    private static bool IsOutsideUse(AttributeData attribute)
    {
        for (var type = attribute.AttributeClass; type is not null; type = type.BaseType)
        {
            if (OutsideUse.Contains(type.Name) || type.GetAttributes().Any(m => m.AttributeClass?.Name == "MeansImplicitUseAttribute")) return true;
        }
        return false;
    }

    // Only the compiler of C# 13 and later has it.
    private static readonly System.Reflection.PropertyInfo? WrittenProperty = typeof(IPropertySymbol).GetProperty("PartialImplementationPart");

    private static List<(IMethodSymbol Symbol, SyntaxNode? Syntax)> Accessors(IPropertySymbol property) =>
        [.. new[] { property.GetMethod, property.SetMethod }.OfType<IMethodSymbol>().Select(a => (a, a.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()))];

    private static bool IsAuto(IPropertySymbol property) =>
        property.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<PropertyDeclarationSyntax>()
            .Any(p => !property.IsAbstract && p.ExpressionBody is null && p.AccessorList is { } list && list.Accessors.All(a => a.Body is null && a.ExpressionBody is null));

    private static bool HasInitializer(ISymbol symbol) => symbol.DeclaringSyntaxReferences.Select(r => r.GetSyntax())
        .Any(s => s is VariableDeclaratorSyntax { Initializer: not null } or PropertyDeclarationSyntax { Initializer: not null });
}
