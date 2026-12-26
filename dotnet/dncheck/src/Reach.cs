using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DnCheck;

/// <summary>
/// What libraries do with our types when a call hands them over: write them out, print them, or create them.
/// Only what a call hands over counts. Where the type or the assembly cannot be told, nothing is used, and the finding stays.
/// </summary>
/// <param name="create">Counts a type as one that is made outside: from data only, or also read there.</param>
/// <param name="construct">Counts those of its constructors as called that a mark of .NET names.</param>
internal sealed class Reach(SemanticModel model, Names names, Usage usage, Libraries libraries, Action<ITypeSymbol, Use> create, Action<ITypeSymbol, int> construct)
{
    private readonly HashSet<ITypeSymbol> written = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ITypeSymbol> printed = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ITypeSymbol> passed = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ITypeSymbol> compared = new(SymbolEqualityComparer.Default);

    public void Call(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        if (method is { Name: "ToString", Parameters.Length: 0 }) this.Printed(method.ContainingType);
        this.Handed(method, node);
        if (names.IsOurs(method)) return;
        var type = (method.ReducedFrom ?? method).ContainingType?.Name ?? "";
        var values = node.ArgumentList.Arguments.Select(a => a.Expression).ToList();
        this.Scan(method, values);
        this.Given(method, values);
        if (Frameworks.Serializes(type, method.Name))
        {
            foreach (var value in values) this.Written(model.GetTypeInfo(value).Type);
        }
        else this.GivenAsObject(method, node);
        // Middleware by convention. The generic form says by itself what it calls.
        if (method.Name == "UseMiddleware")
        {
            foreach (var member in values.OfType<TypeOfExpressionSyntax>().Select(v => model.GetTypeInfo(v.Type).Type).OfType<INamedTypeSymbol>().SelectMany(t => t.GetMembers()).Where(m => m.Name is "Invoke" or "InvokeAsync"))
                usage.Add(member, Use.Call | Use.ResultUsed | Use.Mention | Use.Framework);
        }
        if (Frameworks.Prints(type, method.Name))
        {
            foreach (var value in values.Select(v => model.GetTypeInfo(v).Type))
            {
                this.Printed(value);
                // A log can take an object apart.
                if (type == "LoggerExtensions") this.Passed(value);
                if (method.Name == "Join" && value is not null) this.Printed(Element(value));
            }
        }
        if (Frameworks.Routes(type, method.Name))
        {
            foreach (var handler in values.Select(v => model.GetSymbolInfo(v)).Select(i => i.Symbol ?? (i.CandidateSymbols.Length == 1 ? i.CandidateSymbols[0] : null)).OfType<IMethodSymbol>())
            {
                foreach (var parameter in handler.Parameters) create(parameter.Type, Use.Fill);
                this.Reply(handler.ReturnType);
            }
        }
    }

    /// <summary>`typeof(T)` in the hands of a library: it may make one, and read it.</summary>
    public void Given(IMethodSymbol method, IEnumerable<ExpressionSyntax> values)
    {
        var looks = this.LooksAtTypes(method) || Frameworks.Serializes(method.ContainingType.Name);
        // These take the one without parameters, and no other.
        var marks = Frameworks.Serializes(method.ContainingType.Name) ? 1 : Libraries.Reflects(method) ? -1 : method.Parameters.Aggregate(0, (all, p) => all | Libraries.Marks(p));
        if (!looks && marks == 0) return;
        foreach (var type in values.SelectMany(TypesIn).Select(t => model.GetTypeInfo(t.Type).Type).OfType<ITypeSymbol>())
        {
            construct(type, marks);
            if (!looks) continue;
            if (!Frameworks.IsForTests(method)) create(type, Libraries.OnlyFills(method) ? Use.Give | Use.Setting : Use.Track);
            else if (method.MethodKind == MethodKind.Constructor) usage.Add(type, Use.Create | Use.Mention);
        }
    }

    /// <summary>A value that a library takes as `object` can only be looked at by reflection.</summary>
    public void GivenAsObject(IMethodSymbol method, ExpressionSyntax node)
    {
        if (!method.Parameters.Any(IsObject) || !this.LooksAtTypes(method)) return;
        // `Assert.NotNull(x)` looks at nothing in x, `Assert.Equivalent(x, y)` at everything.
        if (Frameworks.IsForTests(method) && !method.Name.Contains("Equivalent", StringComparison.Ordinal)) return;
        foreach (var argument in Arguments(model.GetOperation(node)).Where(a => a.Parameter is { } p && IsObject(p)))
        {
            foreach (var value in argument.Value is IArrayCreationOperation { Initializer: { } list } ? list.ElementValues : [argument.Value])
            {
                var type = Unboxed(value);
                // It says so itself when it also sets what it finds, as `Bind` does.
                if (type is not null && Libraries.Reflects(method)) create(type, Libraries.OnlyFills(method) ? Use.Give | Use.Setting : Use.Track);
                else this.Written(type);
            }
        }
    }

    private static IEnumerable<IArgumentOperation> Arguments(IOperation? operation) => operation switch
    {
        IInvocationOperation call => call.Arguments,
        IObjectCreationOperation creation => creation.Arguments,
        _ => [],
    };

    private static ITypeSymbol? Unboxed(IOperation value) => (value is IConversionOperation { IsImplicit: true } boxed ? boxed.Operand : value).Type;

    /// <summary>An object under a type parameter, in the hands of a library or of generic code of ours. .NET's lists and tasks only carry it.</summary>
    public void Handed(IMethodSymbol method, ExpressionSyntax node)
    {
        var declared = method.ReducedFrom ?? method.OriginalDefinition;
        if ((!method.IsGenericMethod && !method.ContainingType.IsGenericType) || !this.IsStrange(method) || !declared.Parameters.Any(p => Libraries.Takes(declared, p))) return;
        foreach (var argument in Arguments(model.GetOperation(node)).Where(a => a.Parameter is { } p && Libraries.Takes(declared, p.OriginalDefinition))) this.Passed(Unboxed(argument.Value));
    }

    /// <summary>`new Message&lt;Order> { Value = order }`.</summary>
    public void Put(AssignmentExpressionSyntax node)
    {
        if (model.GetSymbolInfo(node.Left).Symbol is IPropertySymbol { ContainingType.IsGenericType: true } property && property.ContainingType.OriginalDefinition.TypeParameters.Any(t => Libraries.Holds(property.OriginalDefinition.Type, t)) && this.IsStrange(property)) this.Passed(model.GetTypeInfo(node.Right).Type);
    }

    private bool IsStrange(ISymbol symbol) => names.IsOurs(symbol) || (libraries.IsPackage(symbol.ContainingAssembly) && !Frameworks.IsForTests(symbol));

    /// <summary>The comparison that the compiler gives a record looks at all that an object of it stores.</summary>
    public void Compared(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named || !this.compared.Add(type)) return;
        if (named.IsAnonymousType)
        {
            foreach (var property in named.GetMembers().OfType<IPropertySymbol>()) this.Compared(property.Type);
        }
        if (named.IsTupleType || named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            foreach (var argument in named.TypeArguments) this.Compared(argument);
        }
        for (var t = named; t is not null && Names.IsRecord(t) && names.IsOurs(t); t = t.BaseType)
        {
            if (t.GetMembers("Equals").OfType<IMethodSymbol>().Any(m => !Names.ByCompiler(m) && m.Parameters is [var other] && SymbolEqualityComparer.Default.Equals(other.Type, t))) return;
            var fields = t.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic).ToList();
            foreach (var stored in fields.Where(f => !f.IsImplicitlyDeclared).Concat<ISymbol>(t.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic && p.GetMethod is { } get && (Names.ByCompiler(get) || fields.Exists(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p))))))
            {
                usage.Add(stored, Use.Read | Use.Framework);
                this.Compared((stored as IPropertySymbol)?.Type ?? ((IFieldSymbol)stored).Type);
            }
        }
    }

    // With all that it holds.
    private void Passed(ITypeSymbol? type)
    {
        if (type is null) return;
        if (Element(type) is { } element)
        {
            this.Passed(element);
            return;
        }
        if (type is INamedTypeSymbol { IsGenericType: true, TypeKind: not TypeKind.Delegate, Name: not "Expression" } holder && Frameworks.IsOfNet(holder))
        {
            foreach (var argument in holder.TypeArguments) this.Passed(argument);
        }
        if (!names.IsOurs(type) || !this.passed.Add(type)) return;
        usage.Add(type, Use.Pass);
        for (var t = type; t is not null && names.IsOurs(t); t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic)) this.Passed(property.Type);
        }
    }

    private bool LooksAtTypes(IMethodSymbol method) => libraries.IsPackage(method.ContainingAssembly) || Libraries.Reflects(method.ReducedFrom ?? method);

    private static bool IsObject(IParameterSymbol parameter) => (parameter is { IsParams: true, Type: IArrayTypeSymbol many } ? many.ElementType : parameter.Type).SpecialType == SpecialType.System_Object;

    // `typeof(A)`, or a list of them.
    private static IEnumerable<TypeOfExpressionSyntax> TypesIn(ExpressionSyntax value) => value switch
    {
        TypeOfExpressionSyntax of => [of],
        ArrayCreationExpressionSyntax { Initializer: { } list } => list.Expressions.SelectMany(TypesIn),
        ImplicitArrayCreationExpressionSyntax many => many.Initializer.Expressions.SelectMany(TypesIn),
        CollectionExpressionSyntax many => many.Elements.OfType<ExpressionElementSyntax>().SelectMany(e => TypesIn(e.Expression)),
        _ => [],
    };

    public void Text(InterpolationSyntax node)
    {
        // Other handlers, such as a query's, may keep the value as it is.
        if (node.Parent is InterpolatedStringExpressionSyntax text && model.GetTypeInfo(text).ConvertedType is { } target
            && (target.SpecialType is SpecialType.System_String or SpecialType.System_Object || target.Name is "DefaultInterpolatedStringHandler" or "AppendInterpolatedStringHandler")) this.Printed(model.GetTypeInfo(node.Expression).Type);
    }

    public void Text(BinaryExpressionSyntax node)
    {
        if (!node.IsKind(SyntaxKind.AddExpression) || model.GetTypeInfo(node).Type?.SpecialType != SpecialType.System_String) return;
        this.Printed(model.GetTypeInfo(node.Left).Type);
        this.Printed(model.GetTypeInfo(node.Right).Type);
    }

    /// <summary>`Task<Results<Ok<T>, NotFound>>`: what is inside becomes the response.</summary>
    public void Reply(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { Name: "Task" or "ValueTask" or "Results" or "ActionResult" or "IAsyncEnumerable" or "ChannelReader", IsGenericType: true } wrapper)
        {
            foreach (var argument in wrapper.TypeArguments) this.Reply(argument);
        }
        else this.Written(type);
    }

    private static ITypeSymbol? Element(ITypeSymbol type) => type is IArrayTypeSymbol array ? array.ElementType
        : type.SpecialType == SpecialType.System_String ? null
        : type.AllInterfaces.Prepend(type).OfType<INamedTypeSymbol>().FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0];

    private static bool Has(ISymbol symbol, string attribute) => symbol.GetAttributes().Any(a => a.AttributeClass?.Name == attribute);

    // System.Text.Json reads every public property, and those of the values it finds there. A converter may do anything.
    private void Written(ITypeSymbol? type)
    {
        if (type is null || Has(type, "JsonConverterAttribute")) return;
        if (Element(type) is { } element)
        {
            this.Written(element);
            return;
        }
        if (type is not INamedTypeSymbol { SpecialType: SpecialType.None } named || (!names.IsOurs(type) && named.TypeArguments.IsEmpty) || !this.written.Add(type)) return;
        for (var t = named; t is not null; t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(IsWritten))
            {
                usage.Add(property, Use.Read | Use.Framework);
                if (!Has(property, "JsonConverterAttribute")) this.Written(property.Type);
            }
        }
    }

    private static bool IsWritten(IPropertySymbol property) => property is { IsStatic: false, GetMethod: not null, Parameters.IsEmpty: true }
        && (property.GetMethod.DeclaredAccessibility == Accessibility.Public || Has(property, "JsonIncludeAttribute"))
        // Any other condition looks at the value first.
        && !property.GetAttributes().Any(a => a.AttributeClass?.Name == "JsonIgnoreAttribute" && a.NamedArguments.All(n => n.Value.Value is 1));

    // The ToString that the compiler gives a record reads every public property and field.
    private void Printed(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        if (type is not INamedTypeSymbol named || !Names.IsRecord(named) || !names.IsOurs(type) || !this.printed.Add(type)) return;
        for (var t = named; t is not null && names.IsOurs(t); t = t.BaseType)
        {
            if (t.GetMembers("ToString").Concat(t.GetMembers("PrintMembers")).Any(m => !Names.ByCompiler(m))) return;
            foreach (var member in t.GetMembers().Where(m => m is IPropertySymbol { GetMethod: not null, Parameters.IsEmpty: true } or IFieldSymbol && m is { DeclaredAccessibility: Accessibility.Public, IsStatic: false }))
            {
                usage.Add(member, Use.Read | Use.Framework);
                this.Printed((member as IPropertySymbol)?.Type ?? ((IFieldSymbol)member).Type);
            }
        }
    }

    // A library that is given one of our assemblies looks there for what fits it.
    private void Scan(IMethodSymbol method, List<ExpressionSyntax> values)
    {
        var known = Frameworks.ScannedBy(method.Name);
        if (known is null && !libraries.IsPackage(method.ContainingAssembly)) return;
        // A filter may leave any of them out.
        if (values.Exists(v => v is AnonymousFunctionExpressionSyntax or IdentifierNameSyntax or MemberAccessExpressionSyntax && model.GetTypeInfo(v).ConvertedType is INamedTypeSymbol { DelegateInvokeMethod.ReturnType.SpecialType: SpecialType.System_Boolean })) return;
        var assemblies = values.SelectMany(v => v is CollectionExpressionSyntax many ? many.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression) : v is ImplicitArrayCreationExpressionSyntax list ? list.Initializer.Expressions : [v]).Select(this.AssemblyOf).ToList();
        // `FromAssemblyContaining<T>()`, and a list of types that each stand for their assembly.
        if (method.Name.Contains("Assembl", StringComparison.Ordinal)) assemblies.AddRange(method.TypeArguments.Select(t => t.ContainingAssembly).Concat(values.OfType<TypeOfExpressionSyntax>().Select(this.TypeOf)));
        else if (method.Parameters.Any(p => p is { IsParams: true, Type: IArrayTypeSymbol { ElementType: { Name: "Type", ContainingNamespace.Name: "System" } } })) assemblies.AddRange(values.SelectMany(TypesIn).Select(this.TypeOf));
        foreach (var project in assemblies.OfType<IAssemblySymbol>().Select(names.OwnerOf).OfType<string>())
        {
            foreach (var kind in known is null ? libraries.Family(method.ContainingAssembly) : [known]) usage.Add(Frameworks.Scan(project, kind), Use.Call);
            if (known == Frameworks.Validator && values.Exists(v => v.IsKind(SyntaxKind.TrueLiteralExpression))) usage.Add(Frameworks.Scan(project, Frameworks.InternalValidator), Use.Call);
        }
    }

    private IAssemblySymbol? TypeOf(TypeOfExpressionSyntax of) => model.GetTypeInfo(of.Type).Type?.ContainingAssembly;

    private IAssemblySymbol? AssemblyOf(ExpressionSyntax value) => value switch
    {
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Assembly", Expression: TypeOfExpressionSyntax of } => this.TypeOf(of),
        InvocationExpressionSyntax call when model.GetSymbolInfo(call).Symbol is IMethodSymbol { Name: "GetExecutingAssembly", ContainingType.Name: "Assembly" } => model.Compilation.Assembly,
        IdentifierNameSyntax name when model.GetSymbolInfo(name).Symbol is ILocalSymbol { DeclaringSyntaxReferences: [var place] } && place.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } first } => this.AssemblyOf(first),
        _ => null,
    };
}
