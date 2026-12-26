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
        if (Reflects(method)) return !method.Parameters.Any(p => IsValue(p.Type, of));
        return this.IsPackage(method.ContainingAssembly) && !method.Parameters.Any(p => Carries(p.Type, of));
    }

    /// <summary>Whether it gives back what it has made: one, or many in a collection of .NET. Then the caller is the one to read it.</summary>
    public static bool HandsOut(IMethodSymbol method, ITypeParameterSymbol of)
    {
        var type = method.ReturnType;
        while (type is INamedTypeSymbol { Name: "Task" or "ValueTask" or "Nullable", TypeArguments: [var inner] }) type = inner;
        return IsValue(type, of) && (type is not INamedTypeSymbol many || many.ContainingNamespace.ToDisplayString().StartsWith("System", StringComparison.Ordinal));
    }

    /// <summary>.NET's settings only fill an object. It is our code that reads it.</summary>
    public static bool OnlyFills(ISymbol symbol) => symbol.ContainingAssembly?.Name is { } name && (name.StartsWith("Microsoft.Extensions.Configuration", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions.Options", StringComparison.Ordinal));

    /// <summary>
    /// What becomes of the type argument itself. A package that gets `RegisterOption&lt;T>(key)` makes one for our code to read. When it answers with something of its own for this type,
    /// as in `GetCollection&lt;T>()`, or marks what it looks at, as EF Core does, it may read as well. .NET's JSON is as in JetBrains: the type that is named counts as read.
    /// </summary>
    public Use Named(IMethodSymbol method, ITypeParameterSymbol of) =>
        OnlyFills(method) || (this.IsPackage(method.ContainingAssembly) && (HandsOut(method, of) || (Marks(of) == 0 && (OnlyFills(method.ReturnType) || !Carries(method.ReturnType, of))))) ? Use.Give : Use.Track;

    /// <summary>Whether it takes an object under a type parameter of its own and gives none back, as in `Publish(order)`. `Some(order)` only wraps it.</summary>
    public static bool Takes(IMethodSymbol method, IParameterSymbol parameter) => method.TypeParameters.Any(t => IsValue(parameter.Type, t) && !Carries(method.ReturnType, t));

    // One of them, or many.
    private static bool IsValue(ITypeSymbol type, ITypeParameterSymbol of) => type switch
    {
        ITypeParameterSymbol => SymbolEqualityComparer.Default.Equals(type, of),
        IArrayTypeSymbol array => IsValue(array.ElementType, of),
        INamedTypeSymbol { TypeArguments: [var item] } many => many.AllInterfaces.Prepend(many).Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable) && IsValue(item, of),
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
