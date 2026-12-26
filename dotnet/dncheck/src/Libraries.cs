using Microsoft.CodeAnalysis;

namespace DnCheck;

/// <summary>
/// What code outside the solution does with a type of ours, told by its signature and by the marks that .NET puts on code that uses reflection.
/// No library is known by name. .NET's own code says by such a mark when it does more than the signature shows, a package need not.
/// </summary>
internal sealed class Libraries(Compilation compilation, Names names)
{
    private readonly Dictionary<IAssemblySymbol, bool> packages = compilation.References
        .Select(r => (Assembly: compilation.GetAssemblyOrModuleSymbol(r) as IAssemblySymbol, r.Display)).Where(r => r.Assembly is not null && names.OwnerOf(r.Assembly) is null)
        .GroupBy(r => r.Assembly!, SymbolEqualityComparer.Default)
        .ToDictionary(g => (IAssemblySymbol)g.Key!, g => !g.Any(r => IsFramework(r.Display ?? "")) && !IsTrimmable((IAssemblySymbol)g.Key!), (IEqualityComparer<IAssemblySymbol>)SymbolEqualityComparer.Default);

    /// <summary>Whether this may use reflection and not say so.</summary>
    public bool IsPackage(IAssemblySymbol? assembly) => assembly is not null && this.packages.GetValueOrDefault(assembly);

    // `packs/Microsoft.NETCore.App.Ref/10.0.0/ref/net10.0/System.Runtime.dll`, or the same as a package.
    private static bool IsFramework(string path) => path.Split('/', '\\').Any(p => p.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) && p.EndsWith(".App.Ref", StringComparison.OrdinalIgnoreCase));

    private static bool IsTrimmable(IAssemblySymbol assembly) =>
        assembly.GetAttributes().Any(a => a.AttributeClass?.Name == "AssemblyMetadataAttribute" && a.ConstructorArguments is [{ Value: "IsTrimmable" }, { Value: string yes }] && yes.Equals("True", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether .NET's own mark says that this looks at types while it runs.</summary>
    public static bool Reflects(IMethodSymbol method) => Has(method, "RequiresUnreferencedCodeAttribute") || Has(method.ContainingType, "RequiresUnreferencedCodeAttribute");

    /// <summary>What .NET's own mark says that this does with the members of a type, as in DynamicallyAccessedMemberTypes.</summary>
    public static int Marks(ISymbol parameter) => parameter.GetAttributes()
        .Where(a => a.AttributeClass?.Name == "DynamicallyAccessedMembersAttribute" && a.ConstructorArguments.Length == 1)
        .Select(a => Convert.ToInt32(a.ConstructorArguments[0].Value, System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();

    /// <summary>Whether this method must make the type argument itself, or look at it by reflection: nobody gives it one.</summary>
    /// <param name="method">As it is declared, with the `this` of an extension method.</param>
    public bool Makes(IMethodSymbol method, ITypeParameterSymbol of)
    {
        if (Frameworks.IsForTests(method)) return false;
        var given = method.Parameters.Where(p => p.RefKind != RefKind.Out);
        if (Reflects(method)) return !given.Any(p => IsValue(p.Type, of));
        return this.IsPackage(method.ContainingAssembly) && !given.Any(p => Carries(p.Type, of));
    }

    /// <summary>Whether it gives back what it has made, as it is or in something of .NET, such as a list or a task. Then the caller is the one to read it.</summary>
    public static bool HandsOut(IMethodSymbol method, ITypeParameterSymbol of) => Holds(method.ReturnType, of) || method.Parameters.Any(p => p.RefKind == RefKind.Out && Holds(p.Type, of)) || method.Parameters.Any(p => MadeInto(method, p, of));

    // `Query&lt;A, B, R>(sql, (a, b) => ...)`: our code gets an A and makes the R of it that the caller gets.
    private static bool MadeInto(IMethodSymbol method, IParameterSymbol parameter, ITypeParameterSymbol of) => (parameter.Type as INamedTypeSymbol)?.DelegateInvokeMethod is { ReturnType: ITypeParameterSymbol result } ours
        && !SymbolEqualityComparer.Default.Equals(result, of) && ours.Parameters.Any(p => Holds(p.Type, of)) && Holds(method.ReturnType, result);

    /// <summary>It is one, or something of .NET with some in it. Only .NET is known to do nothing with them.</summary>
    public static bool Holds(ITypeSymbol type, ITypeParameterSymbol of) => type switch
    {
        ITypeParameterSymbol => SymbolEqualityComparer.Default.Equals(type, of),
        IArrayTypeSymbol array => Holds(array.ElementType, of),
        INamedTypeSymbol { IsGenericType: true } many => Frameworks.IsOfNet(many) && many.TypeArguments.Any(a => Holds(a, of)),
        _ => false,
    };

    /// <summary>.NET's settings only fill an object. It is our code that reads it.</summary>
    public static bool OnlyFills(ISymbol symbol) => symbol.ContainingAssembly?.Name is { } name && (name.StartsWith("Microsoft.Extensions.Configuration", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions.Options", StringComparison.Ordinal));

    /// <summary>
    /// What becomes of the type argument itself. A package that answers with one, or with .NET's options for it, has made it for our code to read.
    /// Any other may be there to read it: `GetCollection&lt;T>()`, or `AddType&lt;T>()` of a server that shows every property. .NET's JSON is as in JetBrains: the type that is named counts as read.
    /// </summary>
    public Use Named(IMethodSymbol method, ITypeParameterSymbol of) =>
        OnlyFills(method) || (this.IsPackage(method.ContainingAssembly) && OnlyFills(method.ReturnType)) ? Use.Give | Use.Setting
        : this.IsPackage(method.ContainingAssembly) && HandsOut(method, of) ? Use.Give | Use.Watch
        : this.IsPackage(method.ContainingAssembly) && Marks(of) == 0 && !Carries(method.ReturnType, of) ? Use.Tell : Use.Track;

    /// <summary>
    /// Whether an object goes in here under a type parameter, as in `Publish(order)` or `orders.Insert(order)`.
    /// Generic code cannot name a property, so whatever it does it does with all of the object. That it gives the object back does not say that it has only looked at it.
    /// </summary>
    public static bool Takes(IMethodSymbol method, IParameterSymbol parameter) => parameter.RefKind != RefKind.Out && method.TypeParameters.Concat(method.ContainingType.TypeParameters).Any(t => Holds(parameter.Type, t));

    // One of them, or many.
    private static bool IsValue(ITypeSymbol type, ITypeParameterSymbol of) => type switch
    {
        ITypeParameterSymbol => SymbolEqualityComparer.Default.Equals(type, of),
        IArrayTypeSymbol array => IsValue(array.ElementType, of),
        INamedTypeSymbol { TypeArguments: [var item] } many => many.AllInterfaces.Prepend(many).Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable) && IsValue(item, of),
        _ => false,
    };

    /// <summary>`Publish(order)`: nothing with an order in it comes back, and nobody else brings one along, so the library itself looks at it. `Validate(rules, order)` leaves that to the rules.</summary>
    public static bool Keeps(IMethodSymbol method, IParameterSymbol parameter) => !Frameworks.OnlyChecks(method)
        && method.TypeParameters.Any(t => Holds(parameter.Type, t) && !Carries(method.ReturnType, t) && !method.Parameters.Any(p => !SymbolEqualityComparer.Default.Equals(p, parameter) && Mentions(p.Type)));

    /// <summary>A type parameter is in it.</summary>
    public static bool Mentions(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => Mentions(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(Mentions),
        _ => false,
    };

    // What a delegate takes, the library has to come up with. What it gives back is the caller's.
    private static bool Carries(ITypeSymbol type, ITypeParameterSymbol of) => type switch
    {
        ITypeParameterSymbol => SymbolEqualityComparer.Default.Equals(type, of),
        IArrayTypeSymbol array => Carries(array.ElementType, of),
        INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } call } => Carries(call.ReturnType, of),
        INamedTypeSymbol named => named.TypeArguments.Any(a => Carries(a, of)),
        _ => false,
    };

    /// <summary>This library and the parts that belong to it: `FluentValidation` for `FluentValidation.DependencyInjectionExtensions`.</summary>
    public IEnumerable<string> Family(IAssemblySymbol library) => this.packages.Where(p => p.Value).Select(p => p.Key.Name)
        .Where(n => n == library.Name || n.StartsWith(library.Name + ".", StringComparison.Ordinal) || library.Name.StartsWith(n + ".", StringComparison.Ordinal));

    private static bool Has(ISymbol? symbol, string attribute) => symbol?.GetAttributes().Any(a => a.AttributeClass?.Name == attribute) == true;
}
