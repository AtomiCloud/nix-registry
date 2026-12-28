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
    public Looks Looks { get; } = new(model, names, usage);

    public void Call(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        if (method is { Name: "ToString", Parameters.Length: 0 }) this.Looks.At(Flow.Printed, method.ContainingType);
        this.Handed(method, node);
        if ((node.Expression as MemberAccessExpressionSyntax)?.Expression is { } receiver)
        {
            this.Receiver(method, receiver);
            if (this.BecomesJson(receiver)) foreach (var argument in node.ArgumentList.Arguments) this.Looks.At(Flow.Real, argument.Expression);
        }
        if (names.IsOurs(method)) return;
        this.Compare(node, method);
        if (method.ContainingType is { Name: "Type" or "RuntimeReflectionExtensions" or "TypeExtensions" } && Frameworks.LooksInside(method.Name) && (node.Expression as MemberAccessExpressionSyntax)?.Expression is { } from)
            this.Inspect(from, node.ArgumentList.Arguments is [var first, ..] && model.GetConstantValue(first.Expression).Value is string one ? Flow.OneOf(one) : method.Name is "GetFields" or "GetMembers" or "GetRuntimeFields" ? Flow.Fields : Flow.Shown, 0);
        if (method is { Name: "Cast" or "OfType", TypeArguments: [var heir] } && node.Expression.DescendantNodes().OfType<SimpleNameSyntax>().Any(n => n.Identifier.ValueText == "CreateInstance")) this.Looks.MakesHeir(heir, 1);
        this.Named(method, node);
        // `type.GetCustomAttribute<JobAttribute>()`
        if (method is { Name: "GetCustomAttribute" or "GetCustomAttributes", TypeArguments: [var mark] } && Searches(node)) this.Looks.MakesHeir(mark, 3);
        // `Results.Problem(extensions: bag)`
        if (method.Parameters.Any(p => !p.IsParams && p.Type is INamedTypeSymbol { TypeArguments: [{ SpecialType: SpecialType.System_String }, { SpecialType: SpecialType.System_Object }] })) this.Looks.At(Flow.Shown, model.Compilation.ObjectType);
        var type = (method.ReducedFrom ?? method).ContainingType?.Name ?? "";
        var values = node.ArgumentList.Arguments.Select(a => a.Expression).ToList();
        this.Scan(method, values);
        this.Given(method, values);
        if (Frameworks.Serializes(type, method.Name))
        {
            // `Serialize((object)shape)` asks for what it really is.
            foreach (var value in values)
            {
                if (Bare(value) is CastExpressionSyntax wide && model.GetTypeInfo(wide).Type?.SpecialType == SpecialType.System_Object) this.Looks.At(Flow.Real, wide.Expression);
                else this.Looks.At(values.Exists(v => TypeOf(v) is not null) ? Flow.Real : Flow.Shown, value, model.GetTypeInfo(value).Type ?? model.GetTypeInfo(value).ConvertedType);
            }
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
            foreach (var value in values)
            {
                this.Looks.At(Flow.Printed, value);
                // A log can take an object apart.
                if (type == "LoggerExtensions") this.Looks.At(Flow.Passed, value);
                if (method.Name == "Join" && model.GetTypeInfo(value).Type is { } many) this.Looks.At(Flow.Printed, Element(many));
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

    // The `order` of `order.GetType()`.
    private static ExpressionSyntax? TypeOf(ExpressionSyntax value) => value is InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetType", Expression: var of } } ? of : null;

    private static ExpressionSyntax Bare(ExpressionSyntax value)
    {
        while (value is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax) value = value is ParenthesizedExpressionSyntax inner ? inner.Expression : ((PostfixUnaryExpressionSyntax)value).Operand;
        return value;
    }

    /// <summary>`GetTypes().Where(t => t.IsAssignableTo(typeof(IJob)))`, or by an attribute of ours: whatever it finds may be made.</summary>
    public void Searched(TypeOfExpressionSyntax node)
    {
        if (model.GetTypeInfo(node.Type).Type is not { } type) return;
        var asks = node.Parent switch
        {
            // `typeof(IJob).IsAssignableFrom(t)`
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "IsAssignableFrom" or "IsInstanceOfType" } => true,
            // `t.IsAssignableTo(typeof(IJob))`, `t.GetInterfaces().Contains(typeof(IJob))`, `t.IsDefined(typeof(JobAttribute))`
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "IsAssignableTo" or "IsSubclassOf" or "IsDefined" or "GetCustomAttribute" or "GetCustomAttributes" or "Contains" } } } => true,
            // `i.GetGenericTypeDefinition() == typeof(IHandler<>)`, `t.BaseType == typeof(Job)`
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression } both => both.DescendantNodes().OfType<SimpleNameSyntax>().Any(n => n.Identifier.ValueText is "GetGenericTypeDefinition" or "BaseType"),
            _ => false,
        };
        if (asks && Searches(node)) this.Looks.MakesHeir(type is INamedTypeSymbol { IsUnboundGenericType: true } open ? open.OriginalDefinition : type, 3);
    }

    private static bool Searches(SyntaxNode node) => node.Ancestors().OfType<TypeDeclarationSyntax>().LastOrDefault() is { } type
        && type.DescendantNodes().OfType<SimpleNameSyntax>().Any(n => n.Identifier.ValueText is "GetTypes" or "GetExportedTypes" or "DefinedTypes" or "ExportedTypes");

    // `Type.GetType("Lib.Job")` and `typeof(Job).GetMethod("Run")`, as long as the text stands there.
    private void Named(IMethodSymbol method, InvocationExpressionSyntax node)
    {
        if (method.ContainingType.Name != "Type" || node.ArgumentList.Arguments is not [var first, ..] || model.GetConstantValue(first.Expression).Value is not string text) return;
        if (method.Name == "GetMethod" && node.Expression is MemberAccessExpressionSyntax { Expression: var of }) this.Inspect(of, Flow.OneOf(text), 0);
        if (method.Name != "GetType" || model.Compilation.GetTypeByMetadataName(text.Split(',')[0].Trim()) is not { } type || !names.IsOurs(type)) return;
        usage.Add(type, Use.Create | Use.Mention);
        construct(type, 3);
    }

    /// <summary>`(IPlugin)Activator.CreateInstance(type)`, also with `as` and `is`.</summary>
    public void MakesHeir(ITypeSymbol? type, ExpressionSyntax value)
    {
        value = Bare(value);
        // `var one = Activator.CreateInstance(type); if (one is IPlugin plugin)`.
        if (value is IdentifierNameSyntax && model.GetSymbolInfo(value).Symbol is ILocalSymbol { DeclaringSyntaxReferences: [var place] } && place.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } first }) value = Bare(first);
        if (value is not InvocationExpressionSyntax { ArgumentList.Arguments: var given } call || given.Any(a => a.Expression is TypeOfExpressionSyntax)) return;
        if (model.GetSymbolInfo(call).Symbol is IMethodSymbol { Name: "CreateInstance" or "GetServiceOrCreateInstance", IsGenericMethod: false, ContainingType.Name: "Activator" or "ActivatorUtilities" or "Assembly" } made) this.Looks.MakesHeir(type, made.ContainingType.Name == "ActivatorUtilities" ? 3 : given.Count == 1 ? 1 : 3);
    }

    /// <summary>`typeof(T)` in the hands of a library: it may make one, and read it.</summary>
    public void Given(IMethodSymbol method, IEnumerable<ExpressionSyntax> values)
    {
        var looks = this.LooksAtTypes(method) || Frameworks.Serializes(method.ContainingType.Name);
        // These take the one without parameters, and no other.
        var marks = Frameworks.Serializes(method.ContainingType.Name) ? 1 : Libraries.Reflects(method) ? -1 : method.Parameters.Aggregate(0, (all, p) => all | Libraries.Marks(p));
        if (looks) foreach (var value in values.Select(TypeOf).OfType<ExpressionSyntax>()) this.Looks.At(Flow.Real, value);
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
                else if (Boxed(value).Syntax is ExpressionSyntax text) this.Looks.At(Flow.Real, text, type);
            }
        }
    }

    private static IEnumerable<IArgumentOperation> Arguments(IOperation? operation) => operation switch
    {
        IInvocationOperation call => call.Arguments,
        IObjectCreationOperation creation => creation.Arguments,
        _ => [],
    };

    /// <summary>The value as it was before it became an `object`.</summary>
    public static IOperation Boxed(IOperation value) => value is IConversionOperation { IsImplicit: true } boxed ? boxed.Operand : value;

    private static ITypeSymbol? Unboxed(IOperation value) => Boxed(value).Type;

    /// <summary>An object under a type parameter, in the hands of a library or of code of ours. .NET's lists and tasks only carry it.</summary>
    public void Handed(IMethodSymbol method, SyntaxNode node)
    {
        var declared = (method.ReducedFrom ?? method).OriginalDefinition;
        if (names.IsOurs(method))
        {
            if (!declared.Parameters.Any(p => IsObject(p) || Libraries.Mentions(p.Type))) return;
            if (method.IsAbstract) this.Looks.Unseen(declared);
            foreach (var argument in Arguments(model.GetOperation(node)).Where(a => a.Parameter is not null)) this.Looks.Into((IMethodSymbol)argument.Parameter!.ContainingSymbol, argument.Parameter, argument.Value);
            return;
        }
        if ((!method.IsGenericMethod && !method.ContainingType.IsGenericType) || !this.IsPackage(method) || !declared.Parameters.Any(p => Libraries.Takes(declared, p))) return;
        foreach (var argument in Arguments(model.GetOperation(node)).Where(a => a.Parameter is { } p && Libraries.Takes(declared, p.OriginalDefinition)))
        {
            if (Boxed(argument.Value).Syntax is not ExpressionSyntax text) continue;
            this.Looks.At(Flow.Passed, text, Unboxed(argument.Value));
            if (Libraries.Keeps(declared, argument.Parameter!.OriginalDefinition)) this.Looks.At(Flow.Shown, text, Unboxed(argument.Value));
        }
    }

    /// <summary>`Animal one = cat`, `Send(cat)`, `b ? cat : dog`: any place where a value becomes something wider.</summary>
    public void Widen(ExpressionSyntax node)
    {
        // Comparing and joining texts looks at the value first, and is known elsewhere. So is what a method does with an `object`.
        if (node.Parent is BinaryExpressionSyntax both && !both.IsKind(SyntaxKind.CoalesceExpression)) return;
        if (node.Parent is ArgumentSyntax { Parent.Parent: { } call } && model.GetTypeInfo(node).ConvertedType?.SpecialType == SpecialType.System_Object && model.GetSymbolInfo(call).Symbol is IMethodSymbol { MethodKind: not MethodKind.DelegateInvoke } method && method.OriginalDefinition.Parameters.Any(IsObject)) return;
        this.Looks.Widen(node);
    }

    // `cat.Ship()` with `Ship(this Animal one)`, and `cat.Save()` with `Animal.Save() => Db.Insert(this)`.
    private void Receiver(IMethodSymbol method, ExpressionSyntax value)
    {
        var to = method.ReducedFrom is { Parameters: [var first, ..] } ? first.Type : names.IsOurs(method) && !method.IsStatic ? method.ContainingType : null;
        if (to is not null && to.SpecialType != SpecialType.System_Object && !Libraries.Mentions(to)) this.Looks.Widen(model.GetTypeInfo(value).Type, to);
    }

    // `problem.Extensions["data"] = order`: .NET's own mark says that this becomes JSON.
    private bool BecomesJson(ExpressionSyntax? holder) => holder is not null && model.GetSymbolInfo(holder).Symbol is IPropertySymbol { Type.SpecialType: not SpecialType.System_Object } into && Has(into, "JsonExtensionDataAttribute");

    /// <summary>`new Message&lt;Order> { Value = order }`.</summary>
    public void Put(AssignmentExpressionSyntax node)
    {
        if (this.BecomesJson(node.Left is ElementAccessExpressionSyntax at ? at.Expression : node.Left is ImplicitElementAccessSyntax ? (node.Parent?.Parent as AssignmentExpressionSyntax)?.Left : null)) this.Looks.At(Flow.Real, node.Right);
        if (model.GetSymbolInfo(node.Left).Symbol is not { ContainingType: { } holder } member || (member as IPropertySymbol)?.OriginalDefinition.Type is not { } declared) return;
        if (names.IsOurs(member)) this.Looks.Put(member, declared, node.Right);
        else if (holder.IsGenericType && holder.OriginalDefinition.TypeParameters.Any(t => Libraries.Holds(declared, t)) && this.IsPackage(member)) this.Looks.At(Flow.Passed, node.Right);
    }

    private bool IsPackage(ISymbol symbol) => libraries.IsPackage(symbol.ContainingAssembly) && !Frameworks.IsForTests(symbol);

    // `object.Equals(a, b)` and `a.Equals(b)` run what the record itself says.
    private void Compare(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        if (method is not { Name: "Equals" or "GetHashCode", ContainingType.SpecialType: SpecialType.System_Object or SpecialType.System_ValueType }) return;
        foreach (var value in node.ArgumentList.Arguments.Select(a => a.Expression)) this.Looks.At(Flow.Compared, value);
        if ((node.Expression as MemberAccessExpressionSyntax)?.Expression is { } self && !method.IsStatic) this.Looks.At(Flow.Compared, self);
    }

    // `typeof(T).GetProperties()` or `value.GetType().GetProperties()`, also by way of a variable. Of a type that is named here, only the names may be wanted: that reads what a library had filled, and nothing else.
    private void Inspect(ExpressionSyntax from, string what, int steps)
    {
        switch (from)
        {
            case TypeOfExpressionSyntax of when model.GetTypeInfo(of.Type).Type is { } type:
                if (what == Flow.Fields && type is not ITypeParameterSymbol) this.Looks.At(what, type);
                this.Looks.At(type is not ITypeParameterSymbol && Flow.One(what) is null ? Flow.Passed : what == Flow.Fields ? Flow.Shown : what, type); break;
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetType", Expression: var value } }: this.Looks.At(what == Flow.Fields ? Flow.Shown : what, value); break;
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetTypeInfo", Expression: var type } }: this.Inspect(type, what, steps); break;
            case IdentifierNameSyntax or MemberAccessExpressionSyntax when steps < 3 && model.GetSymbolInfo(from).Symbol is { Kind: SymbolKind.Local or SymbolKind.Field, DeclaringSyntaxReferences: [var place] }
                && place.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } first } && first.SyntaxTree == from.SyntaxTree: this.Inspect(first, what, steps + 1); break;
            default: break;
        }
    }

    private bool LooksAtTypes(IMethodSymbol method) => libraries.IsPackage(method.ContainingAssembly) || Libraries.Reflects(method.ReducedFrom ?? method);

    public static bool IsObject(IParameterSymbol parameter) => (parameter is { IsParams: true, Type: IArrayTypeSymbol many } ? many.ElementType : parameter.Type).SpecialType == SpecialType.System_Object;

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
            && (target.SpecialType is SpecialType.System_String or SpecialType.System_Object || target.Name is "DefaultInterpolatedStringHandler" or "AppendInterpolatedStringHandler")) this.Looks.At(Flow.Printed, node.Expression);
    }

    public void Text(BinaryExpressionSyntax node)
    {
        if (!node.IsKind(SyntaxKind.AddExpression) || model.GetTypeInfo(node).Type?.SpecialType != SpecialType.System_String) return;
        this.Looks.At(Flow.Printed, node.Left);
        this.Looks.At(Flow.Printed, node.Right);
    }

    /// <summary>`Task<Results<Ok<T>, NotFound>>`: what is inside becomes the response.</summary>
    public void Reply(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { Name: "Task" or "ValueTask" or "Results" or "ActionResult" or "IAsyncEnumerable" or "ChannelReader", IsGenericType: true } wrapper)
        {
            foreach (var argument in wrapper.TypeArguments) this.Reply(argument);
        }
        else this.Looks.At(Flow.Shown, type);
    }

    public static ITypeSymbol? Element(ITypeSymbol type) => type is IArrayTypeSymbol array ? array.ElementType
        : type.SpecialType == SpecialType.System_String ? null
        : type.AllInterfaces.Prepend(type).OfType<INamedTypeSymbol>().FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0];

    public static bool Has(ISymbol symbol, string attribute) => symbol.GetAttributes().Any(a => a.AttributeClass?.Name == attribute);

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
            // A container registers what implements an interface of its own library, too.
            foreach (var kind in known is null ? libraries.Family(method.ContainingAssembly) : known == Frameworks.Container && libraries.IsPackage(method.ContainingAssembly) ? [known, .. libraries.Family(method.ContainingAssembly)] : [known]) usage.Add(Frameworks.Scan(project, kind), Use.Call);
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
