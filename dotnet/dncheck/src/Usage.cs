using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DnCheck;

[Flags]
internal enum Use
{
    None = 0,
    Mention = 1,
    Read = 2,
    Write = 4,
    Call = 8,
    ResultUsed = 16,
    Create = 32,
    Subscribe = 64,
    AwaitDiscarded = 128,
    Framework = 256,
}

/// <summary>
/// A symbol's identity: where it is declared. Two projects can hold different objects for one symbol
/// (when their references differ, or for two target frameworks), so object equality would miss uses across them.
/// </summary>
internal readonly record struct Key(string? File, SyntaxTree? Generated, int Start, SymbolKind Kind, ISymbol? Undeclared)
{
    private Key(SyntaxTree tree, int start, SymbolKind kind)
        // A generator's output has the same made-up path in every project.
        : this(Path.IsPathRooted(tree.FilePath) ? tree.FilePath : null, Path.IsPathRooted(tree.FilePath) ? null : tree, start, kind, null)
    {
    }

    public static Key Of(ISymbol symbol)
    {
        symbol = symbol.OriginalDefinition;
        if (symbol.DeclaringSyntaxReferences is { Length: > 0 } declared) return new Key(declared[0].SyntaxTree, declared[0].Span.Start, symbol.Kind);
        return symbol.Locations.FirstOrDefault(l => l.IsInSource) is { } place
            ? new Key(place.SourceTree!, place.SourceSpan.Start, symbol.Kind)
            : new Key(null, null, 0, symbol.Kind, symbol);
    }

    public bool Equals(Key other) => this.Start == other.Start && this.Kind == other.Kind && this.File == other.File && this.Generated == other.Generated
        && SymbolEqualityComparer.Default.Equals(this.Undeclared, other.Undeclared);

    public override int GetHashCode() => HashCode.Combine(this.File, this.Generated, this.Start, this.Kind);
}

/// <summary>What production code and test code each do with every symbol declared in the solution.</summary>
internal sealed class Usage
{
    private readonly ConcurrentDictionary<Key, int> uses = new();

    /// <summary>Parameters, locals and local functions: only the walk over method bodies sees these.</summary>
    public ConcurrentBag<(ISymbol Symbol, bool IsTest)> Inner { get; } = [];

    /// <summary>Projects with a name that means nothing. Rare in code that builds, so worth a full look for errors.</summary>
    public ConcurrentDictionary<Compilation, bool> Doubtful { get; } = [];

    public void Add(ISymbol symbol, Use use, bool isTest)
    {
        var bits = (int)use << (isTest ? 16 : 0);
        this.uses.AddOrUpdate(Key.Of(symbol), bits, (_, old) => old | bits);
    }

    public Use Of(ISymbol symbol, bool productionOnly)
    {
        if (!this.uses.TryGetValue(Key.Of(symbol), out var bits)) return Use.None;
        return (Use)(productionOnly ? bits & 0xFFFF : (bits & 0xFFFF) | (bits >> 16));
    }
}

internal static class UsageCollector
{
    public static Usage Collect(List<LoadedProject> projects)
    {
        var usage = new Usage();
        var ours = projects.Select(p => p.Compilation.Assembly.Name).ToHashSet(StringComparer.Ordinal);
        var conversions = projects.Any(p => p.Compilation.ContainsSymbolsWithName(
            n => n is WellKnownMemberNames.ImplicitConversionName or WellKnownMemberNames.ExplicitConversionName, SymbolFilter.Member));
        Parallel.ForEach(
            projects.SelectMany(p => p.Compilation.SyntaxTrees.Select(t => (p, t))),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount) },
            work => new Walker(usage, ours, work.p.Compilation.GetSemanticModel(work.t), work.p.IsTest, conversions).Visit(work.t.GetRoot()));
        // The build was fine, so an error here means this is not the code it compiled: a generator that gave nothing, for one.
        if (usage.Doubtful.Keys.SelectMany(c => c.GetDiagnostics()).FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } error)
            throw new InvalidOperationException($"the code could not be read the way the build read it: {error}");
        return usage;
    }

    private sealed class Walker(Usage usage, HashSet<string> ours, SemanticModel model, bool isTest, bool conversions)
        : CSharpSyntaxWalker(SyntaxWalkerDepth.Node)
    {
        private readonly Stack<ISymbol> inside = new();
        private readonly HashSet<ISymbol> frameworkTypes = new(SymbolEqualityComparer.Default);

        public override void Visit(SyntaxNode? node)
        {
            if (node is null) return;
            ISymbol? declared = node switch
            {
                FieldDeclarationSyntax or EventFieldDeclarationSyntax or BaseNamespaceDeclarationSyntax or GlobalStatementSyntax => null,
                MemberDeclarationSyntax or LocalFunctionStatementSyntax => model.GetDeclaredSymbol(node),
                _ => null,
            };
            if (declared is not null) this.inside.Push(declared);
            this.Declare(node, declared);
            if (conversions && node is ExpressionSyntax expression && model.GetConversion(expression).MethodSymbol is { } convert)
                this.Record(convert, Use.Call | Use.ResultUsed | Use.Read);
            base.Visit(node);
            if (declared is not null) this.inside.Pop();
        }

        private void Declare(SyntaxNode node, ISymbol? declared)
        {
            switch (node)
            {
                case LocalFunctionStatementSyntax when declared is IMethodSymbol local:
                    usage.Inner.Add((local, isTest));
                    break;
                case VariableDeclaratorSyntax { Parent.Parent: LocalDeclarationStatementSyntax { UsingKeyword.RawKind: 0 } or ForStatementSyntax or UsingStatementSyntax }:
                case SingleVariableDesignationSyntax:
                    if (model.GetDeclaredSymbol(node) is ILocalSymbol variable) usage.Inner.Add((variable, isTest));
                    break;
                // A lambda that becomes a query expression has its shape dictated by the query API.
                case ParameterSyntax parameter when Lambda(parameter) is { } owner && model.GetTypeInfo(owner).ConvertedType?.Name != "Expression":
                    if (model.GetDeclaredSymbol(node) is IParameterSymbol { IsDiscard: false } lambda) usage.Inner.Add((lambda, isTest));
                    break;
                case CatchDeclarationSyntax when node is CatchDeclarationSyntax { Identifier.RawKind: not 0 }:
                    if (model.GetDeclaredSymbol(node) is ILocalSymbol caught) usage.Inner.Add((caught, isTest));
                    break;
                case ConstructorDeclarationSyntax { Initializer: null } when declared is IMethodSymbol { IsStatic: false } constructor:
                    this.ImplicitBase(constructor.ContainingType);
                    break;
                case ClassDeclarationSyntax { BaseList.Types: var bases } type when declared is INamedTypeSymbol symbol && !bases.Any(b => b is PrimaryConstructorBaseTypeSyntax)
                    && (type.ParameterList is not null || symbol.InstanceConstructors.Any(c => c.IsImplicitlyDeclared)):
                    this.ImplicitBase(symbol);
                    break;
                case MethodDeclarationSyntax when declared is IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method:
                    if (IsAction(method)) foreach (var parameter in method.Parameters) this.CreatedByFramework(parameter.Type, members: true);
                    break;
                default: break;
            }
        }

        // `class B : A` calls A's constructor without a word.
        private void ImplicitBase(INamedTypeSymbol type)
        {
            if (type is not { TypeKind: TypeKind.Class, BaseType: { } basis } || !ours.Contains(basis.ContainingAssembly.Name)) return;
            this.Record(basis.InstanceConstructors.Where(c => c.Parameters.All(p => p.IsOptional || p.IsParams)).MinBy(c => c.Parameters.Length), Use.Call | Use.ResultUsed);
        }

        // Members the compiler calls by their name alone.
        private void Pattern(ExpressionSyntax value, int at, params string[] names) => this.Pattern(model.GetTypeInfo(value).Type, at, names);

        private void Pattern(ITypeSymbol? type, int at, params string[] names)
        {
            if (type is not INamedTypeSymbol { ContainingAssembly: { } assembly } || !ours.Contains(assembly.Name)) return;
            foreach (var member in names.SelectMany(n => model.LookupSymbols(at, type, n, includeReducedExtensionMethods: true))) this.Record(member, Use.Call | Use.ResultUsed | Use.Read);
        }

        // ASP.NET builds the arguments of controller actions from the request.
        private static bool IsAction(IMethodSymbol method)
        {
            if (method is not { DeclaredAccessibility: Accessibility.Public, IsStatic: false }) return false;
            for (var type = method.ContainingType; type is not null; type = type.BaseType)
            {
                if (type.Name == "ControllerBase" || type.GetAttributes().Any(a => a.AttributeClass?.Name is "ApiControllerAttribute" or "ControllerAttribute")) return true;
            }
            return false;
        }

        private void CreatedByFramework(ITypeSymbol type, bool members)
        {
            if (type is IArrayTypeSymbol array) this.CreatedByFramework(array.ElementType, members);
            if (type is not INamedTypeSymbol named || !this.frameworkTypes.Add(named)) return;
            foreach (var argument in named.TypeArguments) this.CreatedByFramework(argument, members);
            if (named.OriginalDefinition.ContainingAssembly is not { } assembly || !ours.Contains(assembly.Name)) return;
            usage.Add(named.OriginalDefinition, Use.Create | Use.Mention, isTest);
            if (!members) return;
            for (var t = named; t is not null && ours.Contains(t.ContainingAssembly.Name); t = t.BaseType)
            {
                foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
                {
                    usage.Add(property.OriginalDefinition, Use.Write | Use.Framework, isTest);
                }
            }
        }

        // .NET marks type parameters whose constructors or members a framework reaches by reflection
        // (dependency injection, options, EF Core's DbSet). Follow those marks instead of a list of names.
        private void TypeArguments(ISymbol symbol)
        {
            var (parameters, arguments) = symbol switch
            {
                IMethodSymbol { IsGenericMethod: true } m => ((m.ReducedFrom ?? m.OriginalDefinition).TypeParameters, m.TypeArguments),
                INamedTypeSymbol { IsGenericType: true } t => (t.OriginalDefinition.TypeParameters, t.TypeArguments),
                _ => ([], []),
            };
            for (var i = 0; i < parameters.Length && i < arguments.Length; i++)
            {
                if (arguments[i] is not INamedTypeSymbol argument) continue;
                var marks = parameters[i].GetAttributes()
                    .Where(a => a.AttributeClass?.Name == "DynamicallyAccessedMembersAttribute" && a.ConstructorArguments.Length == 1)
                    .Select(a => Convert.ToInt32(a.ConstructorArguments[0].Value, System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
                const int Constructors = 0x1 | 0x3 | 0x4, Methods = 0x8, Properties = 0x200;
                // Known creators that carry no marks.
                var fills = symbol is IMethodSymbol { ContainingType.Name: "JsonSerializer", Name: "Deserialize" or "DeserializeAsync" }
                    or IMethodSymbol { ContainingType.Name: "HttpContentJsonExtensions" or "HttpClientJsonExtensions", Name: "ReadFromJsonAsync" or "GetFromJsonAsync" or "ReadFromJsonAsAsyncEnumerable" or "GetFromJsonAsAsyncEnumerable" };
                if (fills || symbol is IMethodSymbol { ContainingType.Name: "FilterCollection" }) marks |= Constructors;
                if ((marks & Constructors) == 0 && !parameters[i].HasConstructorConstraint) continue;
                if (argument.OriginalDefinition.ContainingAssembly is not { } assembly || !ours.Contains(assembly.Name)) continue;
                usage.Add(argument.OriginalDefinition, Use.Create | Use.Mention, isTest);
                if ((marks & Methods) != 0)
                {
                    foreach (var method in argument.GetMembers().OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public))
                        usage.Add(method.OriginalDefinition, Use.Call | Use.ResultUsed | Use.Mention | Use.Framework, isTest);
                }
                if ((marks & Properties) == 0 && !fills) continue;
                for (var t = argument; t is not null && t.ContainingAssembly is not null && ours.Contains(t.ContainingAssembly.Name); t = t.BaseType)
                {
                    foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
                        usage.Add(property.OriginalDefinition, Use.Write | Use.Read | Use.Framework, isTest);
                }
            }
        }

        public override void VisitUsingDirective(UsingDirectiveSyntax node)
        {
            // An import alone does not make a type used.
            if (node.Alias is not null) base.VisitUsingDirective(node);
        }

        public override void VisitNameColon(NameColonSyntax node)
        {
            if (node.Parent is SubpatternSyntax) this.Visit(node.Name);
        }

        public override void VisitIdentifierName(IdentifierNameSyntax node) => this.Name(node);

        public override void VisitGenericName(GenericNameSyntax node)
        {
            this.Name(node);
            base.VisitGenericName(node);
        }

        public override void VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            this.Creation(node);
            base.VisitObjectCreationExpression(node);
        }

        public override void VisitImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node)
        {
            this.Creation(node);
            base.VisitImplicitObjectCreationExpression(node);
        }

        public override void VisitConstructorInitializer(ConstructorInitializerSyntax node)
        {
            this.Record(model.GetSymbolInfo(node).Symbol, Use.Call | Use.ResultUsed);
            base.VisitConstructorInitializer(node);
        }

        public override void VisitPrimaryConstructorBaseType(PrimaryConstructorBaseTypeSyntax node)
        {
            this.Record(model.GetSymbolInfo(node).Symbol, Use.Call | Use.ResultUsed);
            base.VisitPrimaryConstructorBaseType(node);
        }

        public override void VisitAttribute(AttributeSyntax node)
        {
            if (model.GetSymbolInfo(node).Symbol is IMethodSymbol constructor)
            {
                this.Record(constructor, Use.Call | Use.ResultUsed);
                this.Record(constructor.ContainingType, Use.Create | Use.Mention);
            }
            base.VisitAttribute(node);
        }

        public override void VisitCollectionExpression(CollectionExpressionSyntax node)
        {
            var type = model.GetTypeInfo(node).ConvertedType;
            this.Record(type, Use.Create | Use.Mention);
            if (model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.ICollectionExpressionOperation { ConstructMethod: { } method }) this.Record(method, Use.Call | Use.ResultUsed);
            this.Pattern(type, node.SpanStart, "Add");
            base.VisitCollectionExpression(node);
        }

        public override void VisitSpreadElement(SpreadElementSyntax node)
        {
            this.Pattern(node.Expression, node.SpanStart, WellKnownMemberNames.GetEnumeratorMethodName);
            base.VisitSpreadElement(node);
        }

        public override void VisitLocalDeclarationStatement(LocalDeclarationStatementSyntax node)
        {
            if (!node.UsingKeyword.IsKind(SyntaxKind.None)) this.Disposed(node.Declaration);
            base.VisitLocalDeclarationStatement(node);
        }

        public override void VisitUsingStatement(UsingStatementSyntax node)
        {
            this.Disposed(node.Declaration);
            if (node.Expression is { } value) this.Pattern(value, node.SpanStart, "Dispose", "DisposeAsync");
            base.VisitUsingStatement(node);
        }

        private void Disposed(VariableDeclarationSyntax? declaration)
        {
            if (declaration is not null) this.Pattern(declaration.Type, declaration.SpanStart, "Dispose", "DisposeAsync");
        }

        public override void VisitFixedStatement(FixedStatementSyntax node)
        {
            foreach (var value in node.Declaration.Variables.Select(v => v.Initializer?.Value).OfType<ExpressionSyntax>()) this.Pattern(value, node.SpanStart, "GetPinnableReference");
            base.VisitFixedStatement(node);
        }

        public override void VisitListPattern(ListPatternSyntax node)
        {
            if (model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.IListPatternOperation pattern)
            {
                this.Record(pattern.LengthSymbol, Use.Read);
                this.Record(pattern.IndexerSymbol, Use.Read);
            }
            base.VisitListPattern(node);
        }

        public override void VisitSlicePattern(SlicePatternSyntax node)
        {
            if (model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.ISlicePatternOperation slice) this.Record(slice.SliceSymbol, Use.Call | Use.ResultUsed | Use.Read);
            base.VisitSlicePattern(node);
        }

        // `x[^1]` and `x[1..]` read x's length, and a range calls Slice.
        private void ImplicitIndex(ExpressionSyntax node, BracketedArgumentListSyntax list)
        {
            if (list.Arguments is not [{ Expression: var index }] || model.GetTypeInfo(index).Type?.Name is not ("Index" or "Range")) return;
            if (model.GetOperation(node) is not Microsoft.CodeAnalysis.Operations.IImplicitIndexerReferenceOperation access) return;
            this.Record(access.LengthSymbol, Use.Read);
            this.Record(access.IndexerSymbol, Use.Call | Use.ResultUsed | Access(node));
        }

        // `if (x)` and `x && y` call operator true or false.
        private void Condition(ExpressionSyntax? node)
        {
            if (node is not null && model.GetTypeInfo(node).Type is INamedTypeSymbol { SpecialType: SpecialType.None } type)
            {
                foreach (var member in type.GetMembers(WellKnownMemberNames.TrueOperatorName)) this.Record(member, Use.Call | Use.ResultUsed);
            }
        }

        public override void VisitIfStatement(IfStatementSyntax node)
        {
            this.Condition(node.Condition);
            base.VisitIfStatement(node);
        }

        public override void VisitWhileStatement(WhileStatementSyntax node)
        {
            this.Condition(node.Condition);
            base.VisitWhileStatement(node);
        }

        public override void VisitDoStatement(DoStatementSyntax node)
        {
            this.Condition(node.Condition);
            base.VisitDoStatement(node);
        }

        public override void VisitForStatement(ForStatementSyntax node)
        {
            this.Condition(node.Condition);
            base.VisitForStatement(node);
        }

        public override void VisitConditionalExpression(ConditionalExpressionSyntax node)
        {
            this.Condition(node.Condition);
            base.VisitConditionalExpression(node);
        }

        public override void VisitTypeOfExpression(TypeOfExpressionSyntax node)
        {
            // Reflection may create it: `[ClassData(typeof(X))]`, containers, serializers.
            this.Record(model.GetTypeInfo(node.Type).Type, Use.Create);
            base.VisitTypeOfExpression(node);
        }

        public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
        {
            this.Record(model.GetSymbolInfo(node).Symbol, Access(node));
            this.ImplicitIndex(node, node.ArgumentList);
            base.VisitElementAccessExpression(node);
        }

        public override void VisitElementBindingExpression(ElementBindingExpressionSyntax node)
        {
            this.Record(model.GetSymbolInfo(node).Symbol, Use.Read | Use.Write);
            this.ImplicitIndex(node, node.ArgumentList);
            base.VisitElementBindingExpression(node);
        }

        public override void VisitBinaryExpression(BinaryExpressionSyntax node)
        {
            this.Operator(node);
            if (node.IsKind(SyntaxKind.LogicalAndExpression) || node.IsKind(SyntaxKind.LogicalOrExpression)) this.Condition(node.Left);
            base.VisitBinaryExpression(node);
        }

        public override void VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
        {
            this.Operator(node);
            base.VisitPrefixUnaryExpression(node);
        }

        public override void VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node)
        {
            this.Operator(node);
            base.VisitPostfixUnaryExpression(node);
        }

        public override void VisitCastExpression(CastExpressionSyntax node)
        {
            this.Operator(node);
            base.VisitCastExpression(node);
        }

        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression)) this.Operator(node);
            else if (node.Left is TupleExpressionSyntax or DeclarationExpressionSyntax) this.Deconstruct(model.GetDeconstructionInfo(node));
            base.VisitAssignmentExpression(node);
        }

        public override void VisitForEachStatement(ForEachStatementSyntax node)
        {
            this.ForEach(node);
            base.VisitForEachStatement(node);
        }

        public override void VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
        {
            this.ForEach(node);
            this.Deconstruct(model.GetDeconstructionInfo(node));
            base.VisitForEachVariableStatement(node);
        }

        public override void VisitRecursivePattern(RecursivePatternSyntax node)
        {
            if (node.PositionalPatternClause is not null && model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.IRecursivePatternOperation pattern)
                this.Deconstructed(pattern.DeconstructSymbol);
            base.VisitRecursivePattern(node);
        }

        public override void VisitAwaitExpression(AwaitExpressionSyntax node)
        {
            var info = model.GetAwaitExpressionInfo(node);
            this.Record(info.GetAwaiterMethod, Use.Call | Use.ResultUsed);
            this.Record(info.GetResultMethod, Use.Call | Use.ResultUsed);
            this.Record(info.IsCompletedProperty, Use.Read);
            base.VisitAwaitExpression(node);
        }

        public override void VisitInitializerExpression(InitializerExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.CollectionInitializerExpression))
            {
                foreach (var item in node.Expressions) this.Record(model.GetCollectionInitializerSymbolInfo(item).Symbol, Use.Call);
            }
            base.VisitInitializerExpression(node);
        }

        public override void VisitQueryExpression(QueryExpressionSyntax node)
        {
            foreach (var clause in node.DescendantNodes().OfType<QueryClauseSyntax>())
            {
                var info = model.GetQueryClauseInfo(clause);
                this.Record(info.CastInfo.Symbol, Use.Call | Use.ResultUsed);
                this.Record(info.OperationInfo.Symbol, Use.Call | Use.ResultUsed);
            }
            foreach (var part in node.DescendantNodes().Where(n => n is SelectOrGroupClauseSyntax or OrderingSyntax))
                this.Record(model.GetSymbolInfo(part).Symbol, Use.Call | Use.ResultUsed);
            base.VisitQueryExpression(node);
        }

        private void Creation(BaseObjectCreationExpressionSyntax node)
        {
            this.Record(model.GetSymbolInfo(node).Symbol, Use.Call | Use.ResultUsed);
            this.Record(model.GetTypeInfo(node).Type, Use.Create | Use.Mention);
        }

        private void Operator(ExpressionSyntax node)
        {
            if (model.GetSymbolInfo(node).Symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } method)
                this.Record(method, Use.Call | Use.ResultUsed);
        }

        private void ForEach(CommonForEachStatementSyntax node)
        {
            var info = model.GetForEachStatementInfo(node);
            this.Record(info.GetEnumeratorMethod, Use.Call | Use.ResultUsed);
            this.Record(info.MoveNextMethod, Use.Call | Use.ResultUsed);
            this.Record(info.CurrentProperty, Use.Read);
            this.Record(info.DisposeMethod, Use.Call | Use.ResultUsed);
        }

        private void Deconstruct(DeconstructionInfo info)
        {
            this.Deconstructed(info.Method);
            foreach (var nested in info.Nested) this.Deconstruct(nested);
        }

        // A record's own Deconstruct reads every positional property.
        private void Deconstructed(ISymbol? method)
        {
            this.Record(method, Use.Call | Use.ResultUsed);
            if (method is not IMethodSymbol { IsImplicitlyDeclared: true, ContainingType: { IsRecord: true } type } own) return;
            foreach (var property in own.Parameters.SelectMany(p => type.GetMembers(p.Name)).OfType<IPropertySymbol>()) this.Record(property, Use.Read);
        }

        private void Name(SimpleNameSyntax node)
        {
            var info = model.GetSymbolInfo(node);
            var use = Access(node);
            if (info.Symbol is IParameterSymbol parameter && PassedToItself(node, parameter)) use = Use.Mention;
            if (info.Symbol is IPropertySymbol && (use & Use.Write) != 0 && Unwrap(node).Parent is PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax) use |= Use.Read;
            if (IsNameOf(node)) use = Use.Mention;
            if (info.Symbol is null && info.CandidateReason is not (CandidateReason.MemberGroup or CandidateReason.LateBound)) usage.Doubtful.TryAdd(model.Compilation, true);
            if (info.Symbol is { } symbol) this.Record(symbol, use);
            else foreach (var candidate in info.CandidateSymbols) this.Record(candidate, use | Use.Read | Use.ResultUsed | Use.Create);
        }

        private static LambdaExpressionSyntax? Lambda(ParameterSyntax parameter) =>
            parameter.Parent as LambdaExpressionSyntax ?? (parameter.Parent as ParameterListSyntax)?.Parent as LambdaExpressionSyntax;

        private static bool IsNameOf(SyntaxNode node)
        {
            while (node.Parent is MemberAccessExpressionSyntax) node = node.Parent;
            return node.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } };
        }

        // `M(int a, ct) => inner.M(a, ct)` alone does not make ct used: some implementation has to read it.
        private bool PassedToItself(SimpleNameSyntax node, IParameterSymbol parameter)
        {
            if (parameter.ContainingSymbol is not IMethodSymbol method || node.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } list } argument) return false;
            if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol target || target.Name != method.Name || target.Parameters.Length != method.Parameters.Length || !Related(target.ContainingType, method.ContainingType)) return false;
            var position = argument.NameColon is { } named
                ? target.Parameters.FirstOrDefault(p => p.Name == named.Name.Identifier.ValueText)?.Ordinal ?? -1
                : list.Arguments.IndexOf(argument);
            return position == parameter.Ordinal
                && target.Parameters.Zip(method.Parameters).All(p => SymbolEqualityComparer.Default.Equals(p.First.Type, p.Second.Type));
        }

        private static bool Related(INamedTypeSymbol a, INamedTypeSymbol b)
        {
            static bool Is(INamedTypeSymbol derived, INamedTypeSymbol basis)
            {
                for (var t = derived; t is not null; t = t.BaseType)
                {
                    if (SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, basis.OriginalDefinition)) return true;
                }
                return derived.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, basis.OriginalDefinition));
            }
            return Is(a, b) || Is(b, a);
        }

        private void Record(ISymbol? symbol, Use use)
        {
            if (symbol is null) return;
            this.TypeArguments(symbol);
            symbol = Canonical(symbol);
            if (symbol is IArrayTypeSymbol or IPointerTypeSymbol or IDynamicTypeSymbol) return;
            if (symbol.ContainingAssembly is null || !ours.Contains(symbol.ContainingAssembly.Name))
                return;
            // Recursion and self-mention do not keep a symbol alive.
            if (symbol is IMethodSymbol or INamedTypeSymbol && this.inside.Contains(symbol, SymbolEqualityComparer.Default))
            {
                // A static factory inside the type still creates it.
                if (symbol is INamedTypeSymbol && (use & Use.Create) != 0) usage.Add(symbol, Use.Create, isTest);
                return;
            }
            usage.Add(symbol, use | Use.Mention, isTest);
            // The language demands these in pairs.
            if (symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } && Pairs.TryGetValue(symbol.Name, out var other))
            {
                foreach (var twin in symbol.ContainingType.GetMembers(other)) usage.Add(twin, use | Use.Mention, isTest);
            }
            // Using a member uses its type, unless the use is inside that type.
            for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
            {
                if (!this.inside.Contains(type, SymbolEqualityComparer.Default)) usage.Add(type.OriginalDefinition, Use.Mention, isTest);
            }
        }

        private static readonly Dictionary<string, string> Pairs = new[]
        {
            (WellKnownMemberNames.EqualityOperatorName, WellKnownMemberNames.InequalityOperatorName),
            (WellKnownMemberNames.LessThanOperatorName, WellKnownMemberNames.GreaterThanOperatorName),
            (WellKnownMemberNames.LessThanOrEqualOperatorName, WellKnownMemberNames.GreaterThanOrEqualOperatorName),
            (WellKnownMemberNames.TrueOperatorName, WellKnownMemberNames.FalseOperatorName),
        }.SelectMany(p => new[] { p, (p.Item2, p.Item1) }).ToDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);

        public static ISymbol Canonical(ISymbol symbol)
        {
            if (symbol is IMethodSymbol { ReducedFrom: { } reduced }) symbol = reduced;
            if (symbol is IMethodSymbol { PartialImplementationPart: { } } partial) symbol = partial;
            if (symbol is IAliasSymbol alias) symbol = alias.Target;
            return symbol.OriginalDefinition;
        }

        private static ExpressionSyntax Unwrap(ExpressionSyntax node)
        {
            var whole = node;
            while (true)
            {
                if (whole.Parent is MemberAccessExpressionSyntax member && member.Name == whole) whole = member;
                else if (whole.Parent is MemberBindingExpressionSyntax binding) whole = binding;
                else if (whole.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == whole) whole = conditional;
                else if (whole.Parent is ParenthesizedExpressionSyntax parens) whole = parens;
                else if (whole.Parent is PostfixUnaryExpressionSyntax bang && bang.IsKind(SyntaxKind.SuppressNullableWarningExpression)) whole = bang;
                else return whole;
            }
        }

        private Use Access(ExpressionSyntax node)
        {
            var whole = Unwrap(node);
            switch (whole.Parent)
            {
                case AssignmentExpressionSyntax assignment when assignment.Left == whole:
                    if (assignment.IsKind(SyntaxKind.AddAssignmentExpression) || assignment.IsKind(SyntaxKind.SubtractAssignmentExpression))
                        return Use.Write | Use.Subscribe | (Discarded(assignment) ? Use.None : Use.Read);
                    if (assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression)) return Use.Read | Use.Write;
                    return Use.Write | (Discarded(assignment) ? Use.None : Use.Read);
                case PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax
                    when whole.Parent.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression or SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
                    return Use.Write | (Discarded((ExpressionSyntax)whole.Parent) ? Use.None : Use.Read);
                case ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.OutKeyword }:
                    return Use.Write;
                case ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword }:
                    return Use.Read | Use.Write;
                case ArgumentSyntax { Parent: TupleExpressionSyntax { Parent: AssignmentExpressionSyntax tuple } left } when tuple.Left == left:
                    return Use.Write;
                case InvocationExpressionSyntax call when call.Expression == whole:
                    return Use.Call | Use.Read | (!Discarded(call) ? Use.ResultUsed : Awaited(call) ? Use.AwaitDiscarded : Use.None);
                case ConditionalAccessExpressionSyntax chain when chain.Expression == whole:
                    return Use.Read | Use.ResultUsed;
                default:
                    return Use.Read | Use.Call | Use.ResultUsed;
            }
        }

        private static bool Awaited(SyntaxNode node)
        {
            while (node.Parent is ParenthesizedExpressionSyntax or ConditionalAccessExpressionSyntax) node = node.Parent;
            return node.Parent is AwaitExpressionSyntax;
        }

        // `async Task M() => await X();` drops X's result just like a statement does.
        private static bool DropsValue(TypeSyntax returnType, SyntaxTokenList modifiers) =>
            returnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword }
            || (modifiers.Any(SyntaxKind.AsyncKeyword) && returnType is IdentifierNameSyntax { Identifier.ValueText: "Task" or "ValueTask" });

        private bool Discarded(ExpressionSyntax expression)
        {
            SyntaxNode node = expression;
            while (true)
            {
                switch (node.Parent)
                {
                    case AwaitExpressionSyntax or ParenthesizedExpressionSyntax: node = node.Parent; continue;
                    case ConditionalAccessExpressionSyntax conditional when conditional.WhenNotNull == node: node = conditional; continue;
                    case ExpressionStatementSyntax: return true;
                    case ForStatementSyntax loop: return loop.Initializers.Contains(node) || loop.Incrementors.Contains(node);
                    case InitializerExpressionSyntax initializer: return node is AssignmentExpressionSyntax && (initializer.IsKind(SyntaxKind.ObjectInitializerExpression) || initializer.IsKind(SyntaxKind.WithInitializerExpression));
                    case LambdaExpressionSyntax lambda: return model.GetSymbolInfo(lambda).Symbol is IMethodSymbol target
                        && (target.ReturnsVoid || (target.IsAsync && target.ReturnType is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" }));
                    case ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax method }: return DropsValue(method.ReturnType, method.Modifiers);
                    case ArrowExpressionClauseSyntax { Parent: LocalFunctionStatementSyntax local }: return DropsValue(local.ReturnType, local.Modifiers);
                    case ArrowExpressionClauseSyntax { Parent: ConstructorDeclarationSyntax or DestructorDeclarationSyntax or AccessorDeclarationSyntax { Keyword.RawKind: not (int)SyntaxKind.GetKeyword } }: return true;
                    default: return false;
                }
            }
        }
    }
}
