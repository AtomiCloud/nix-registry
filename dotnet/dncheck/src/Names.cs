using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace DnCheck;

/// <summary>Names every symbol of this solution, the same way in the project that declares it, in those that only see its assembly, and for each target framework.</summary>
/// <param name="owners">The project behind each assembly of ours.</param>
internal sealed class Names(string project, Dictionary<IAssemblySymbol, string> owners)
{
    private readonly ConcurrentDictionary<ISymbol, string?> known = new(SymbolEqualityComparer.Default);

    public bool IsOurs(ISymbol symbol) => symbol.ContainingAssembly is { } assembly && owners.ContainsKey(assembly);

    public string? OwnerOf(IAssemblySymbol assembly) => owners.GetValueOrDefault(assembly);

    /// <summary>Null for what is not ours, or has no name that lasts.</summary>
    public string? Of(ISymbol symbol) => this.known.GetOrAdd(symbol.OriginalDefinition, this.Make);

    /// <summary>The constructors of a type that are not public: another project cannot see them, and a library can call them all the same.</summary>
    public static string Hidden(string type) => $"{type}#private";

    /// <summary>The name of one part of the tuple that a method gives back.</summary>
    public static string Part(string method, int number) => $"{method}#r{number}";

    /// <summary>The tuple that a method gives back, now or later.</summary>
    public static INamedTypeSymbol? Tuple(IMethodSymbol method) =>
        (method.ReturnType is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: [var later] } ? later : method.ReturnType) is INamedTypeSymbol { IsTupleType: true } tuple ? tuple : null;

    /// <summary>Nobody wrote it. In the assembly of another project only the attribute says so.</summary>
    public static bool ByCompiler(ISymbol symbol) => symbol.IsImplicitlyDeclared || symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "CompilerGeneratedAttribute");

    /// <summary>In the assembly of another project a `record struct` is a struct for the compiler. Only a record gets its `==` for free.</summary>
    public static bool IsRecord(INamedTypeSymbol type) => type.IsRecord || (type.IsValueType && type.GetMembers(WellKnownMemberNames.EqualityOperatorName).Any(ByCompiler));

    private string? Make(ISymbol symbol)
    {
        if (!this.IsOurs(symbol)) return null;
        switch (symbol)
        {
            case ILocalSymbol or IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction } or IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } }:
                return this.Here(symbol);
            case IParameterSymbol parameter:
                // Inside an indexer it belongs to the accessor, and outside to the indexer.
                return this.Of(parameter.ContainingSymbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol indexer } ? indexer : parameter.ContainingSymbol) is { } called ? $"{called}#p{parameter.Ordinal}" : null;
            case ITypeParameterSymbol type:
                return this.Of((ISymbol?)type.DeclaringMethod ?? type.DeclaringType!) is { } generic ? $"{generic}#t{type.Ordinal}" : null;
        }
        if (symbol.GetDocumentationCommentId() is not { } id) return null;
        // Two files may each have a type of this name for themselves.
        for (var type = symbol as INamedTypeSymbol ?? symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.IsFileLocal) id += "@" + type.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.FilePath;
        }
        return $"{owners[symbol.ContainingAssembly]}|{id}";
    }

    // Seen only inside its own method. A file that two projects share is the same place in both.
    private string? Here(ISymbol symbol)
    {
        if (symbol.Locations.FirstOrDefault(l => l.IsInSource) is not { } place) return null;
        var file = place.SourceTree!.FilePath;
        return $"{(Path.IsPathRooted(file) ? "" : project)}{file}:{place.SourceSpan.Start}:{symbol.Kind}";
    }
}
