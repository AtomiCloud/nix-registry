using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DnCheck;

/// <summary>
/// What libraries do with our types when a call hands them over: write them out, print them, or create them.
/// Only what a call provably reaches counts. Where the type or the assembly cannot be told, nothing is used, and the finding stays.
/// </summary>
/// <param name="create">Counts a type as one that a framework makes from outside data.</param>
internal sealed class Reach(SemanticModel model, Names names, Usage usage, Action<ITypeSymbol> create)
{
    private readonly HashSet<ITypeSymbol> written = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ITypeSymbol> printed = new(SymbolEqualityComparer.Default);

    public void Call(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        if (method is { Name: "ToString", Parameters.Length: 0 }) this.Printed(method.ContainingType);
        if (names.IsOurs(method)) return;
        var type = (method.ReducedFrom ?? method).ContainingType?.Name ?? "";
        var values = node.ArgumentList.Arguments.Select(a => a.Expression).ToList();
        if (Frameworks.ScannedBy(method.Name) is { } kind) this.Scan(method, values, kind);
        if (Frameworks.Serializes(type, method.Name))
        {
            foreach (var value in values) this.Written(model.GetTypeInfo(value).Type);
        }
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
                if (method.Name == "Join" && value is not null) this.Printed(Element(value));
            }
        }
        if (Frameworks.Routes(type, method.Name))
        {
            foreach (var handler in values.Select(v => model.GetSymbolInfo(v)).Select(i => i.Symbol ?? (i.CandidateSymbols.Length == 1 ? i.CandidateSymbols[0] : null)).OfType<IMethodSymbol>())
            {
                foreach (var parameter in handler.Parameters) create(parameter.Type);
                this.Reply(handler.ReturnType);
            }
        }
    }

    public void Text(InterpolationSyntax node)
    {
        // Other handlers, such as a query's, may keep the value as it is.
        if (node.Parent is InterpolatedStringExpressionSyntax text && model.GetTypeInfo(text).ConvertedType is { } target
            && (target.SpecialType == SpecialType.System_String || target.Name is "DefaultInterpolatedStringHandler" or "AppendInterpolatedStringHandler")) this.Printed(model.GetTypeInfo(node.Expression).Type);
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
        if (type is not INamedTypeSymbol { IsRecord: true } named || !names.IsOurs(type) || !this.printed.Add(type)) return;
        for (var t = named; t is not null && names.IsOurs(t); t = t.BaseType)
        {
            if (t.GetMembers("ToString").Concat(t.GetMembers("PrintMembers")).Any(m => !m.IsImplicitlyDeclared && !Has(m, "CompilerGeneratedAttribute"))) return;
            foreach (var member in t.GetMembers().Where(m => m is IPropertySymbol { GetMethod: not null, Parameters.IsEmpty: true } or IFieldSymbol && m is { DeclaredAccessibility: Accessibility.Public, IsStatic: false }))
            {
                usage.Add(member, Use.Read | Use.Framework);
                this.Printed((member as IPropertySymbol)?.Type ?? ((IFieldSymbol)member).Type);
            }
        }
    }

    private void Scan(IMethodSymbol method, List<ExpressionSyntax> values, string kind)
    {
        // A filter may leave any of them out.
        if (values.Exists(v => v is AnonymousFunctionExpressionSyntax || model.GetTypeInfo(v).ConvertedType?.TypeKind == TypeKind.Delegate)) return;
        var assembly = method.TypeArguments.IsEmpty ? values.Select(this.AssemblyOf).FirstOrDefault(a => a is not null) : method.TypeArguments[0].ContainingAssembly;
        if (assembly is null || names.OwnerOf(assembly) is not { } project) return;
        usage.Add(Frameworks.Scan(project, kind), Use.Call);
        if (kind == Frameworks.Validator && values.Exists(v => v.IsKind(SyntaxKind.TrueLiteralExpression))) usage.Add(Frameworks.Scan(project, Frameworks.InternalValidator), Use.Call);
    }

    private IAssemblySymbol? AssemblyOf(ExpressionSyntax value) => value switch
    {
        TypeOfExpressionSyntax of => model.GetTypeInfo(of.Type).Type?.ContainingAssembly,
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Assembly", Expression: TypeOfExpressionSyntax of } => this.AssemblyOf(of),
        InvocationExpressionSyntax call when model.GetSymbolInfo(call).Symbol is IMethodSymbol { Name: "GetExecutingAssembly", ContainingType.Name: "Assembly" } => model.Compilation.Assembly,
        IdentifierNameSyntax name when model.GetSymbolInfo(name).Symbol is ILocalSymbol { DeclaringSyntaxReferences: [var place] } && place.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } first } => this.AssemblyOf(first),
        _ => null,
    };
}
