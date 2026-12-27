using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DnCheck;

/// <summary>Walks one project's code and writes down what it does with every symbol of this solution.</summary>
internal sealed class Usage
{
    private readonly Names names;
    private readonly Declarations declarations;
    private readonly Compilation compilation;
    private readonly bool conversions;
    private readonly Web web;
    private readonly Libraries libraries;
    private readonly ConcurrentDictionary<SyntaxTree, bool> walked = new();
    private readonly ConcurrentDictionary<string, int> uses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Member> inner = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string From, string To), bool> flows = new();

    public Usage(Compilation compilation, Names names, Declarations declarations)
    {
        (this.compilation, this.names, this.declarations) = (compilation, names, declarations);
        this.web = new Web(compilation);
        this.libraries = new Libraries(compilation, names);
        // Asking for the conversion of every expression is slow, and most solutions declare none.
        this.conversions = compilation.References.Select(compilation.GetAssemblyOrModuleSymbol).OfType<IAssemblySymbol>().Append(compilation.Assembly)
            .Any(a => names.IsOurs(a.GlobalNamespace) && HasConversion(a.GlobalNamespace));
    }

    /// <summary>What somebody else wrote, and not .NET itself.</summary>
    public bool IsPackage(ISymbol symbol) => this.libraries.IsPackage(symbol.ContainingAssembly);

    /// <summary>As one of the rules, the walk shares with them what the compiler finds out about the code.</summary>
    public void Walk(SemanticModel model)
    {
        new Walker(this, this.names, model).Visit(model.SyntaxTree.GetRoot());
        this.walked[model.SyntaxTree] = true;
    }

    public (Dictionary<string, int> Uses, List<Member> Inner, List<(string From, string To)> Flows) Collect()
    {
        // A file that the rules left out, or where the walk failed.
        this.compilation.SyntaxTrees.Where(t => !this.walked.ContainsKey(t)).AsParallel().ForAll(tree => this.Walk(this.compilation.GetSemanticModel(tree)));
        return (new(this.uses, StringComparer.Ordinal), [.. this.inner.OrderBy(i => i.Key, StringComparer.Ordinal).Select(i => i.Value)], [.. this.flows.Keys.OrderBy(f => f.From, StringComparer.Ordinal).ThenBy(f => f.To, StringComparer.Ordinal)]);
    }

    private static bool HasConversion(INamespaceOrTypeSymbol container) =>
        container is INamedTypeSymbol type && (type.MemberNames.Contains(WellKnownMemberNames.ImplicitConversionName) || type.MemberNames.Contains(WellKnownMemberNames.ExplicitConversionName))
        || container.GetMembers().OfType<INamespaceOrTypeSymbol>().Any(HasConversion);

    public void Add(string name, Use use) => this.uses.AddOrUpdate(name, (int)use, (_, old) => old | (int)use);

    public void Add(ISymbol symbol, Use use)
    {
        if (this.names.Of(symbol) is { } name) this.Add(name, use);
    }

    /// <summary>What is done with the first is done with the second.</summary>
    public void Leads(string from, string to) => this.flows[(from, to)] = true;

    // Parameters of lambdas, locals and local functions: only the walk over method bodies sees these.
    private void Declare(ISymbol symbol)
    {
        if (this.declarations.Of(symbol) is { } member) this.inner[member.Id] = member;
    }

    private sealed class Walker : CSharpSyntaxWalker
    {
        private readonly Usage usage;
        private readonly Names names;
        private readonly SemanticModel model;
        private readonly Reach reach;
        private readonly Stack<ISymbol> inside = new();
        private readonly HashSet<(string Type, Use How, Use Inside)> frameworkTypes = [];

        public Walker(Usage usage, Names names, SemanticModel model)
            : base(SyntaxWalkerDepth.Node)
        {
            this.usage = usage;
            this.names = names;
            this.model = model;
            this.reach = new Reach(model, names, usage, usage.libraries, this.CreatedByFramework, this.Constructed);
        }

        public override void Visit(SyntaxNode? node)
        {
            if (node is null) return;
            ISymbol? declared = node switch
            {
                FieldDeclarationSyntax or EventFieldDeclarationSyntax or BaseNamespaceDeclarationSyntax or GlobalStatementSyntax => null,
                MemberDeclarationSyntax or LocalFunctionStatementSyntax => this.model.GetDeclaredSymbol(node),
                _ => null,
            };
            if (declared is not null) this.inside.Push(declared);
            this.Declare(node, declared);
            if (this.usage.conversions && node is ExpressionSyntax expression && this.model.GetConversion(expression).MethodSymbol is { } convert)
                this.Record(convert, Use.Call | Use.ResultUsed | Use.Read);
            if (node is ExpressionSyntax and not LiteralExpressionSyntax and not PredefinedTypeSyntax) this.reach.Widen((ExpressionSyntax)node);
            base.Visit(node);
            if (declared is not null) this.inside.Pop();
        }

        private void Declare(SyntaxNode node, ISymbol? declared)
        {
            if (declared is INamedTypeSymbol { TypeKind: TypeKind.Class } found) this.FoundByWeb(found);
            if (declared is INamedTypeSymbol { IsImplicitlyDeclared: false } heir) this.reach.Looks.Inherits(heir);
            if (declared is IPropertySymbol property && Web.Fills(property) is not Use.None and var fills)
            {
                this.usage.Add(property, fills);
                this.CreatedByFramework(property.Type, Use.Fill);
            }
            switch (node)
            {
                case LocalFunctionStatementSyntax when declared is IMethodSymbol local:
                    this.usage.Declare(local);
                    break;
                case VariableDeclaratorSyntax { Parent.Parent: LocalDeclarationStatementSyntax { UsingKeyword.RawKind: 0 } or ForStatementSyntax or UsingStatementSyntax or FixedStatementSyntax }:
                case SingleVariableDesignationSyntax or ForEachStatementSyntax:
                    if (this.model.GetDeclaredSymbol(node) is not ILocalSymbol variable) break;
                    this.usage.Declare(variable);
                    // A loop sets it.
                    if (node.Parent?.Parent is ForStatementSyntax) this.usage.Add(variable, Use.Write);
                    break;
                case AnonymousMethodExpressionSyntax nameless:
                    if (this.model.GetSymbolInfo(nameless).Symbol is IMethodSymbol method && this.WorksWithoutList(nameless, method)) this.usage.Declare(method);
                    break;
                // A lambda that becomes a query expression has its shape dictated by the query API.
                case ParameterSyntax parameter when Lambda(parameter) is { } owner && this.model.GetTypeInfo(owner).ConvertedType?.Name != "Expression":
                    if (this.model.GetDeclaredSymbol(node) is IParameterSymbol { IsDiscard: false } lambda) this.usage.Declare(lambda);
                    break;
                case CatchDeclarationSyntax when node is CatchDeclarationSyntax { Identifier.RawKind: not 0 }:
                    if (this.model.GetDeclaredSymbol(node) is ILocalSymbol caught) this.usage.Declare(caught);
                    break;
                case ConstructorDeclarationSyntax { Initializer: null } when declared is IMethodSymbol { IsStatic: false } constructor:
                    this.ImplicitBase(constructor.ContainingType);
                    break;
                case ClassDeclarationSyntax { BaseList.Types: var bases } type when declared is INamedTypeSymbol symbol && !bases.Any(b => b is PrimaryConstructorBaseTypeSyntax)
                    && (type.ParameterList is not null || symbol.InstanceConstructors.Any(c => c.IsImplicitlyDeclared)):
                    this.ImplicitBase(symbol);
                    break;
                default: break;
            }
        }

        private void FoundByWeb(INamedTypeSymbol type)
        {
            // Everything that a hub's clients are told goes over the wire.
            if (Web.IsHub(type) && type.BaseType is { TypeArguments: [INamedTypeSymbol client] })
            {
                foreach (var parameter in client.AllInterfaces.Prepend(client).SelectMany(i => i.GetMembers()).OfType<IMethodSymbol>().SelectMany(m => m.Parameters)) this.reach.Reply(parameter.Type);
            }
            if (this.usage.web.Of(type) is not Web.Part.None and var part) this.usage.Add(type, Use.Create | Use.Mention);
            else return;
            var fillsAll = Web.FillsAll(part, type);
            for (var t = type; t is not null && this.names.IsOurs(t); t = t.BaseType)
            {
                foreach (var method in t.GetMembers().OfType<IMethodSymbol>().Where(m => Web.Calls(part, type, m))) this.CalledByWeb(method);
                foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(p => fillsAll && p is { IsStatic: false, SetMethod.DeclaredAccessibility: Accessibility.Public }))
                {
                    this.usage.Add(property, Use.Write | Use.Framework);
                    this.CreatedByFramework(property.Type, Use.Fill);
                }
            }
        }

        // With arguments from a request, and the result becomes the response.
        private void CalledByWeb(IMethodSymbol method)
        {
            this.usage.Add(method, Use.Call | Use.ResultUsed | Use.Mention | Use.Framework);
            foreach (var parameter in method.Parameters) this.CreatedByFramework(parameter.Type, Use.Fill);
            this.reach.Reply(method.ReturnType);
        }

        // `class B : A` calls A's constructor without a word.
        private void ImplicitBase(INamedTypeSymbol type)
        {
            if (type is not { TypeKind: TypeKind.Class, BaseType: { } basis } || !this.names.IsOurs(basis)) return;
            this.Record(basis.InstanceConstructors.Where(c => c.Parameters.All(p => p.IsOptional || p.IsParams)).MinBy(c => c.Parameters.Length), Use.Call | Use.ResultUsed);
        }

        // Members the compiler calls by their name alone.
        private void Pattern(ExpressionSyntax value, int at, params string[] members) => this.Pattern(this.model.GetTypeInfo(value).Type, at, members);

        private void Pattern(ITypeSymbol? type, int at, params string[] members)
        {
            if (type is not INamedTypeSymbol || !this.names.IsOurs(type)) return;
            foreach (var member in members.SelectMany(n => this.model.LookupSymbols(at, type, n, includeReducedExtensionMethods: true))) this.Record(member, Use.Call | Use.ResultUsed | Use.Read);
        }

        // From outside data, with all that the data can hold.
        private void CreatedByFramework(ITypeSymbol type, Use how, Use inside)
        {
            if (type is IArrayTypeSymbol array) this.CreatedByFramework(array.ElementType, inside, inside);
            if (type is ITypeParameterSymbol && this.names.Of(type) is { } open) this.usage.Add(Flow.Mark(Flow.Bound(open), Flow.IsMade(inside, inside)), Use.Read);
            if (type is not INamedTypeSymbol named) return;
            foreach (var argument in named.TypeArguments) this.CreatedByFramework(argument, inside, inside);
            if (this.names.Of(named) is not { } name || !this.frameworkTypes.Add((name, how, inside))) return;
            // Any of them can stand in the data.
            if (named.TypeKind == TypeKind.Enum) this.Parsed(named);
            this.usage.Add(named, Use.Create | Use.Mention | how);
            // Which one it takes is not known, so the others stay as they are.
            foreach (var constructor in named.InstanceConstructors.Where(c => c.Parameters.IsEmpty)) this.usage.Add(constructor, Use.Mention);
            this.usage.Add(Names.Hidden(name), Use.Mention);
            for (var t = named; t is not null && this.names.IsOurs(t); t = t.BaseType)
            {
                foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(p => p is { IsStatic: false, DeclaredAccessibility: Accessibility.Public })) this.CreatedByFramework(property.Type, inside, inside);
                // `AddType<Query>()`: it may call these, and show what comes back.
                if (inside != Use.Tell) continue;
                foreach (var method in t.GetMembers().OfType<IMethodSymbol>().Where(m => m is { IsStatic: false, MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public })) this.CreatedByFramework(method.ReturnType, inside, inside);
            }
        }

        private void CreatedByFramework(ITypeSymbol type, Use how) => this.CreatedByFramework(type, how, how);

        /// <param name="marks">As in DynamicallyAccessedMemberTypes: 1 the public one without parameters, 2 the other public ones, 4 those that are not public.</param>
        private void Constructed(ITypeSymbol type, int marks)
        {
            if (type is ITypeParameterSymbol && this.names.Of(type) is { } open) this.usage.Add(Flow.Mark(Flow.Bound(open), Flow.IsBuilt(marks)), Use.Read);
            if (type is not INamedTypeSymbol named || this.names.Of(named) is not { } name) return;
            if ((marks & 4) != 0) this.usage.Add(Names.Hidden(name), Use.Call | Use.Mention);
            foreach (var constructor in named.InstanceConstructors.Where(c => (marks & (c.DeclaredAccessibility != Accessibility.Public ? 4 : c.Parameters.IsEmpty ? 1 : 2)) != 0)) this.usage.Add(constructor, Use.Call | Use.ResultUsed | Use.Mention);
        }

        // .NET marks type parameters whose constructors or members a framework reaches by reflection
        // (dependency injection, options, EF Core's DbSet). Follow those marks instead of a list of this.names.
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
                if (Frameworks.Compares(symbol, parameters[i].Name) || Frameworks.ComparesInTest(symbol)) this.reach.Looks.At(Flow.Compared, arguments[i]);
                var marks = Libraries.Marks(parameters[i]);
                const int Constructors = 0x1 | 0x3 | 0x4, Methods = 0x8, Properties = 0x200;
                // A mark on the parameter says all, unless one on the method says that there is more.
                var makes = symbol is IMethodSymbol made && (marks == 0 || Libraries.Reflects(made)) && this.usage.libraries.Makes(made.ReducedFrom ?? made.OriginalDefinition, parameters[i]);
                // What the library gives back, our code has to read.
                var giving = symbol is IMethodSymbol { ReducedFrom: var reduced } call ? reduced ?? call.OriginalDefinition : null;
                var named = giving is null ? Use.Track : this.usage.libraries.Named(giving, parameters[i]);
                var inside = giving is not null && named is Use.Track && Libraries.HandsOut(giving, parameters[i]) ? Use.Give : named;
                if (this.names.IsOurs(symbol)) this.reach.Looks.Bind(parameters[i], arguments[i]);
                else if (symbol is IMethodSymbol { ContainingType.SpecialType: SpecialType.System_Enum }) this.Parsed(arguments[i]);
                else if (arguments[i] is ITypeParameterSymbol && !makes && (marks & Properties) != 0) this.CreatedByFramework(arguments[i], named);
                if (makes && !Web.IsComponent(arguments[i])) this.CreatedByFramework(arguments[i], named, inside);
                if (symbol is IMethodSymbol { ContainingType.Name: "FilterCollection" }) marks |= Constructors;
                if (arguments[i] is ITypeParameterSymbol && ((marks & Constructors) != 0 || parameters[i].HasConstructorConstraint)) this.Constructed(arguments[i], marks | (parameters[i].HasConstructorConstraint ? 1 : 0));
                if (arguments[i] is not INamedTypeSymbol argument || ((marks & Constructors) == 0 && !parameters[i].HasConstructorConstraint && !makes)) continue;
                if (!this.names.IsOurs(argument)) continue;
                this.Constructed(argument, makes && symbol is IMethodSymbol looks && Libraries.Reflects(looks) ? -1 : marks | (parameters[i].HasConstructorConstraint ? 1 : 0));
                // Blazor creates it and sets what has an attribute for that, but calls none of its methods.
                if (Web.IsComponent(argument))
                {
                    this.usage.Add(argument, Use.Create | Use.Mention);
                    continue;
                }
                this.usage.Add(argument, Use.Create | Use.Mention | ((marks & Properties) != 0 ? named : Use.None));
                if ((marks & Methods) == 0) continue;
                var isMiddleware = symbol.Name == "UseMiddleware";
                for (var t = argument; t is not null && this.names.IsOurs(t); t = t.BaseType)
                {
                    foreach (var method in t.GetMembers().OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public && (!isMiddleware || m.MethodKind == MethodKind.Constructor || m.Name is "Invoke" or "InvokeAsync")))
                    {
                        if (Web.IsHub(argument) && method.MethodKind == MethodKind.Ordinary) this.CalledByWeb(method);
                        else this.usage.Add(method, Use.Call | Use.ResultUsed | Use.Mention | Use.Framework);
                    }
                }
            }
        }

        // `Enum.Parse<Fruit>(text)` or `(Fruit)number`: any of them can come out.
        private void Parsed(ITypeSymbol type)
        {
            if (type is ITypeParameterSymbol && this.names.Of(type) is { } open) this.usage.Add(Flow.Mark(Flow.Bound(open), Flow.Parsed), Use.Read);
            else if (this.names.IsOurs(type)) foreach (var member in type.GetMembers().OfType<IFieldSymbol>()) this.usage.Add(member, Use.Mention | Use.Framework);
        }

        private void Numbered(CastExpressionSyntax node)
        {
            var type = this.model.GetTypeInfo(node.Type).Type;
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
            if (type is { TypeKind: TypeKind.Enum } && this.model.GetTypeInfo(node.Expression).Type is { TypeKind: not TypeKind.Enum, SpecialType: not SpecialType.System_Object } && !this.model.GetConstantValue(node.Expression).HasValue) this.Parsed(type);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (this.model.GetSymbolInfo(node).Symbol is IMethodSymbol method)
            {
                this.reach.Call(node, method);
                if (method.ContainingType.SpecialType == SpecialType.System_Enum) foreach (var of in node.ArgumentList.Arguments.Select(a => a.Expression).OfType<TypeOfExpressionSyntax>()) this.Parsed(this.model.GetTypeInfo(of.Type).Type!);
            }
            base.VisitInvocationExpression(node);
        }

        public override void VisitInterpolation(InterpolationSyntax node)
        {
            this.reach.Text(node);
            base.VisitInterpolation(node);
        }

        public override void VisitSimpleBaseType(SimpleBaseTypeSyntax node)
        {
            if (this.model.GetTypeInfo(node.Type).Type is INamedTypeSymbol type && Frameworks.IsFixture(type.Name))
            {
                foreach (var argument in type.TypeArguments) this.usage.Add(argument, Use.Create | Use.Mention);
            }
            base.VisitSimpleBaseType(node);
        }

        // A debugger shows an object as an object of this other class.
        private void Shown(AttributeSyntax node)
        {
            foreach (var member in node.DescendantNodes().OfType<TypeOfExpressionSyntax>().Select(o => this.model.GetTypeInfo(o.Type).Type).OfType<INamedTypeSymbol>().SelectMany(t => t.OriginalDefinition.GetMembers()))
                this.usage.Add(member, Use.Call | Use.ResultUsed | Use.Read | Use.Write);
        }

        // `[MemberData("Cases")]`: the member of that name, here or in the type given next to it.
        private void NamedMember(AttributeSyntax node)
        {
            var arguments = node.ArgumentList?.Arguments.Select(a => a.Expression).ToList() ?? [];
            if (arguments.Select(a => this.model.GetConstantValue(a).Value).OfType<string>().FirstOrDefault() is not { } name) return;
            var type = arguments.OfType<TypeOfExpressionSyntax>().Select(o => this.model.GetTypeInfo(o.Type).Type).FirstOrDefault() ?? this.inside.OfType<INamedTypeSymbol>().FirstOrDefault();
            for (; type is not null; type = type.BaseType)
            {
                foreach (var member in type.GetMembers(name)) this.Record(member, Use.Call | Use.Read | Use.ResultUsed);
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
            if (this.model.GetSymbolInfo(node).Symbol is IMethodSymbol above) this.reach.Handed(above, node);
            this.Record(this.model.GetSymbolInfo(node).Symbol, Use.Call | Use.ResultUsed);
            base.VisitConstructorInitializer(node);
        }

        public override void VisitPrimaryConstructorBaseType(PrimaryConstructorBaseTypeSyntax node)
        {
            if (this.model.GetSymbolInfo(node).Symbol is IMethodSymbol above) this.reach.Handed(above, node);
            this.Record(this.model.GetSymbolInfo(node).Symbol, Use.Call | Use.ResultUsed);
            base.VisitPrimaryConstructorBaseType(node);
        }

        public override void VisitAttribute(AttributeSyntax node)
        {
            if (this.model.GetSymbolInfo(node).Symbol is IMethodSymbol constructor)
            {
                this.Record(constructor, Use.Call | Use.ResultUsed);
                this.Record(constructor.ContainingType, Use.Create | Use.Mention);
                if (Frameworks.NamesMember(constructor.ContainingType.Name)) this.NamedMember(node);
                if (constructor.ContainingType.Name == "DebuggerTypeProxyAttribute") this.Shown(node);
                if (constructor.ContainingType.Name == "JsonDerivedTypeAttribute" && node is { ArgumentList.Arguments: [{ Expression: TypeOfExpressionSyntax { Type: var name } }, ..], Parent.Parent: TypeDeclarationSyntax pet } && this.model.GetTypeInfo(name).Type is { } derived)
                {
                    this.CreatedByFramework(derived, Use.Fill);
                    this.reach.Looks.Derived(this.model.GetDeclaredSymbol(pet)!, derived);
                }
                if (!this.names.IsOurs(constructor)) this.reach.Given(constructor, node.ArgumentList?.Arguments.Select(a => a.Expression) ?? []);
            }
            base.VisitAttribute(node);
        }

        public override void VisitCollectionExpression(CollectionExpressionSyntax node)
        {
            var type = this.model.GetTypeInfo(node).ConvertedType;
            this.Record(type, Use.Create | Use.Mention);
            if (this.model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.ICollectionExpressionOperation { ConstructMethod: { } method }) this.Record(method, Use.Call | Use.ResultUsed);
            this.Pattern(type, node.SpanStart, "Add");
            base.VisitCollectionExpression(node);
        }

        public override void VisitSpreadElement(SpreadElementSyntax node)
        {
            if (this.model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.ISpreadOperation spread && node.Parent is ExpressionSyntax list && this.model.GetTypeInfo(list).ConvertedType is { } into) 
            {
                this.reach.Looks.Widen(spread.ElementType, Reach.Element(into));
                this.reach.Looks.IntoBag(spread.ElementType, Reach.Element(into));
            }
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
            if (this.model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.IListPatternOperation pattern)
            {
                this.Record(pattern.LengthSymbol, Use.Read);
                this.Record(pattern.IndexerSymbol, Use.Read);
            }
            base.VisitListPattern(node);
        }

        public override void VisitSlicePattern(SlicePatternSyntax node)
        {
            if (this.model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.ISlicePatternOperation slice) this.Record(slice.SliceSymbol, Use.Call | Use.ResultUsed | Use.Read);
            base.VisitSlicePattern(node);
        }

        // `x[^1]` and `x[1..]` read x's length, and a range calls Slice.
        private void ImplicitIndex(ExpressionSyntax node, BracketedArgumentListSyntax list)
        {
            if (list.Arguments is not [{ Expression: var index }] || this.model.GetTypeInfo(index).Type?.Name is not ("Index" or "Range")) return;
            if (this.model.GetOperation(node) is not Microsoft.CodeAnalysis.Operations.IImplicitIndexerReferenceOperation access) return;
            this.Record(access.LengthSymbol, Use.Read);
            this.Record(access.IndexerSymbol, Use.Call | Use.ResultUsed | Access(node));
        }

        // `if (x)` and `x && y` call operator true or false.
        private void Condition(ExpressionSyntax? node)
        {
            if (node is not null && this.model.GetTypeInfo(node).Type is INamedTypeSymbol { SpecialType: SpecialType.None } type)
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
            var type = this.model.GetTypeInfo(node.Type).Type;
            this.Record(type, Use.Create);
            // Of a type that only a caller knows, `typeof(T).Name` and `typeof(T) == other` make none.
            if (type is ITypeParameterSymbol && node.Parent is not (BinaryExpressionSyntax or MemberAccessExpressionSyntax)) this.Constructed(type, 3 | Flow.Filled);
            this.reach.Searched(node);
            base.VisitTypeOfExpression(node);
        }

        public override void VisitElementAccessExpression(ElementAccessExpressionSyntax node)
        {
            this.Record(this.model.GetSymbolInfo(node).Symbol, Access(node));
            this.ImplicitIndex(node, node.ArgumentList);
            base.VisitElementAccessExpression(node);
        }

        public override void VisitElementBindingExpression(ElementBindingExpressionSyntax node)
        {
            this.Record(this.model.GetSymbolInfo(node).Symbol, Use.Read | Use.Write);
            this.ImplicitIndex(node, node.ArgumentList);
            base.VisitElementBindingExpression(node);
        }

        public override void VisitBinaryExpression(BinaryExpressionSyntax node)
        {
            this.Operator(node);
            this.reach.Text(node);
            if (node.IsKind(SyntaxKind.AsExpression))
            {
                this.reach.MakesHeir(this.model.GetTypeInfo(node).Type, node.Left);
                this.reach.Looks.Asked(this.model.GetTypeInfo(node.Left).Type, this.model.GetTypeInfo(node).Type, node.Left);
            }
            if (node.Kind() is SyntaxKind.AsExpression or SyntaxKind.CoalesceExpression) this.reach.Looks.Widen(this.model.GetTypeInfo(node.Left).Type, this.model.GetTypeInfo(node).Type);
            if (node.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression && this.model.GetTypeInfo(node.Left).Type is { IsTupleType: true } pair) this.reach.Looks.At(Flow.Compared, pair);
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
            this.Numbered(node);
            this.Operator(node);
            this.reach.MakesHeir(this.model.GetTypeInfo(node.Type).Type, node.Expression);
            if (this.model.GetTypeInfo(node.Expression).Type is { SpecialType: not SpecialType.System_Object } from) this.reach.Looks.Asked(from, this.model.GetTypeInfo(node.Type).Type, node.Expression);
            // `(object)row == null` only asks whether there is one.
            if (node.Ancestors().First(a => a is not ParenthesizedExpressionSyntax) is not BinaryExpressionSyntax) this.reach.Looks.Widen(this.model.GetTypeInfo(node.Expression).Type, this.model.GetTypeInfo(node).Type);
            base.VisitCastExpression(node);
        }

        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression)) this.Operator(node);
            else if (node.Left is TupleExpressionSyntax or DeclarationExpressionSyntax) this.Deconstruct(this.model.GetDeconstructionInfo(node));
            else this.reach.Put(node);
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
            this.Deconstruct(this.model.GetDeconstructionInfo(node));
            base.VisitForEachVariableStatement(node);
        }

        public override void VisitDeclarationPattern(DeclarationPatternSyntax node)
        {
            this.Named(node, node.Type);
            base.VisitDeclarationPattern(node);
        }

        public override void VisitRecursivePattern(RecursivePatternSyntax node)
        {
            if (node.PositionalPatternClause is not null && this.model.GetOperation(node) is Microsoft.CodeAnalysis.Operations.IRecursivePatternOperation pattern)
                this.Deconstructed(pattern.DeconstructSymbol);
            if (node.Designation is not null) this.Named(node, node.Type);
            base.VisitRecursivePattern(node);
        }

        public override void VisitVarPattern(VarPatternSyntax node)
        {
            this.Named(node, null);
            base.VisitVarPattern(node);
        }

        // `row is IAudited one`, also with `not`, `and` or `or` around it: from here on the row has another name.
        private void Named(PatternSyntax node, TypeSyntax? asked)
        {
            SyntaxNode? around = node.Parent;
            while (around is UnaryPatternSyntax or BinaryPatternSyntax or ParenthesizedPatternSyntax) around = around.Parent;
            var value = around switch
            {
                IsPatternExpressionSyntax one => one.Expression,
                CasePatternSwitchLabelSyntax { Parent.Parent: SwitchStatementSyntax one } => one.Expression,
                SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax one } => one.GoverningExpression,
                _ => null,
            };
            if (asked is not null && value is not null) this.reach.MakesHeir(this.model.GetTypeInfo(asked).Type, value);
            if (this.model.GetOperation(node) is not Microsoft.CodeAnalysis.Operations.IPatternOperation wider) return;
            this.reach.Looks.Widen(wider.InputType, wider.NarrowedType);
            this.reach.Looks.Asked(wider.InputType, wider.NarrowedType, value);
        }

        public override void VisitAwaitExpression(AwaitExpressionSyntax node)
        {
            var info = this.model.GetAwaitExpressionInfo(node);
            this.Record(info.GetAwaiterMethod, Use.Call | Use.ResultUsed);
            this.Record(info.GetResultMethod, Use.Call | Use.ResultUsed);
            this.Record(info.IsCompletedProperty, Use.Read);
            base.VisitAwaitExpression(node);
        }

        public override void VisitInitializerExpression(InitializerExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.CollectionInitializerExpression))
            {
                foreach (var item in node.Expressions) this.Record(this.model.GetCollectionInitializerSymbolInfo(item).Symbol, Use.Call);
            }
            base.VisitInitializerExpression(node);
        }

        public override void VisitQueryExpression(QueryExpressionSyntax node)
        {
            foreach (var clause in node.DescendantNodes().OfType<QueryClauseSyntax>())
            {
                var info = this.model.GetQueryClauseInfo(clause);
                this.Record(info.CastInfo.Symbol, Use.Call | Use.ResultUsed);
                this.Record(info.OperationInfo.Symbol, Use.Call | Use.ResultUsed);
            }
            foreach (var part in node.DescendantNodes().Where(n => n is SelectOrGroupClauseSyntax or OrderingSyntax))
                this.Record(this.model.GetSymbolInfo(part).Symbol, Use.Call | Use.ResultUsed);
            base.VisitQueryExpression(node);
        }

        private void Creation(BaseObjectCreationExpressionSyntax node)
        {
            var constructor = this.model.GetSymbolInfo(node).Symbol as IMethodSymbol;
            this.Record(constructor, Use.Call | Use.ResultUsed);
            if (constructor is not null) this.reach.Handed(constructor, node);
            if (constructor is not null && !this.names.IsOurs(constructor))
            {
                this.reach.Given(constructor, node.ArgumentList?.Arguments.Select(a => a.Expression) ?? []);
                this.reach.GivenAsObject(constructor, node);
            }
            var type = this.model.GetTypeInfo(node).Type;
            this.Record(type, Use.Create | Use.Mention | Use.Made);
            if (type is INamedTypeSymbol result && !this.names.IsOurs(result) && Web.IsResult(result) && node.ArgumentList is { Arguments: [var value, ..] }) this.reach.Reply(this.model.GetTypeInfo(value.Expression).Type);
        }

        private void Operator(ExpressionSyntax node)
        {
            if (this.model.GetSymbolInfo(node).Symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } method)
                this.Record(method, Use.Call | Use.ResultUsed);
        }

        private void ForEach(CommonForEachStatementSyntax node)
        {
            var info = this.model.GetForEachStatementInfo(node);
            if (node is ForEachStatementSyntax plain) this.reach.Looks.Widen(info.ElementType, this.model.GetDeclaredSymbol(plain)?.Type);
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
            if (method is not IMethodSymbol { ContainingType: var type } own || !Names.ByCompiler(own)) return;
            foreach (var property in own.Parameters.SelectMany(p => type.GetMembers(p.Name)).OfType<IPropertySymbol>()) this.Record(property, Use.Read);
        }

        private void Name(SimpleNameSyntax node)
        {
            var info = this.model.GetSymbolInfo(node);
            var use = Access(node);
            if (info.Symbol is IParameterSymbol parameter && PassedToItself(node, parameter)) use = Use.Mention;
            // `x.P++` and `x.P += 1` call the getter.
            if (info.Symbol is IPropertySymbol && (use & Use.Write) != 0 && Unwrap(node).Parent is PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax or AssignmentExpressionSyntax { RawKind: not (int)SyntaxKind.SimpleAssignmentExpression }) use |= Use.Read;
            if (info.Symbol is IPropertySymbol or IFieldSymbol && (use & Use.Write) != 0 && !this.IsInMaking(node)) use |= Use.Change;
            if (info.Symbol is IPropertySymbol or IFieldSymbol && info.Symbol.ContainingType is { IsGenericType: true } && this.names.IsOurs(info.Symbol) && ((info.Symbol.OriginalDefinition as IPropertySymbol)?.Type ?? (info.Symbol.OriginalDefinition as IFieldSymbol)?.Type) is { } held and not ITypeParameterSymbol && Libraries.Mentions(held)) this.reach.Looks.Reached(info.Symbol, held);
            // To write to one of these changes what it refers to.
            if (info.Symbol is ILocalSymbol { IsRef: true } or IFieldSymbol { RefKind: not RefKind.None } && (use & Use.Write) != 0) use |= Use.Read;
            if (IsNameOf(node)) use = Use.Mention | Use.Named;
            else if (info.Symbol is IMethodSymbol && Unwrap(node) is var given && (given.Parent as InvocationExpressionSyntax)?.Expression != given)
            {
                use |= Use.Subscribe;
                if (this.names.IsOurs(info.Symbol)) this.reach.Looks.Handle((IMethodSymbol)info.Symbol);
            }
            if ((use & Use.ResultUsed) != 0 && info.Symbol is IMethodSymbol giving && Names.Tuple(giving.OriginalDefinition) is not null && this.names.Of(Canonical(giving)) is { } name && this.PartsTaken(node) is { } parts)
            {
                use = (use & ~Use.ResultUsed) | Use.Parts;
                foreach (var part in parts) this.usage.Add(Names.Part(name, part), Use.Read);
            }
            if (info.Symbol is { } symbol) this.Record(symbol, use);
            else foreach (var candidate in info.CandidateSymbols) this.Record(candidate, use | Use.Read | Use.ResultUsed | Use.Create);
        }

        // `new Row { Total = 1 }`, `row with { Total = 1 }`, or its own constructor.
        private bool IsInMaking(SimpleNameSyntax node) =>
            Unwrap(node).Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } or NameEqualsSyntax || this.model.GetEnclosingSymbol(node.SpanStart) is IMethodSymbol { MethodKind: MethodKind.Constructor };

        // `var (a, _) = M();` and `M().A` take one part each. Null where a call takes the tuple as it is.
        private IEnumerable<int>? PartsTaken(SimpleNameSyntax node)
        {
            var whole = Unwrap(node);
            if (whole.Parent is not InvocationExpressionSyntax call || call.Expression != whole) return null;
            SyntaxNode at = call;
            while (true)
            {
                if (at.Parent is ParenthesizedExpressionSyntax or AwaitExpressionSyntax) at = at.Parent;
                else if (at.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait", Parent: InvocationExpressionSyntax waited }) at = waited;
                else break;
            }
            return at.Parent switch
            {
                MemberAccessExpressionSyntax one when this.model.GetSymbolInfo(one).Symbol is IFieldSymbol { CorrespondingTupleField.Name: ['I', 't', 'e', 'm', .. var number] } => [int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) - 1],
                AssignmentExpressionSyntax { Parent: ExpressionStatementSyntax, Left: DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax several } } => Kept(several.Variables, v => v is DiscardDesignationSyntax),
                AssignmentExpressionSyntax { Parent: ExpressionStatementSyntax, Left: TupleExpressionSyntax several } => Kept(several.Arguments, a => a.Expression is DeclarationExpressionSyntax { Designation: DiscardDesignationSyntax } || this.model.GetSymbolInfo(a.Expression).Symbol is IDiscardSymbol),
                _ => null,
            };
        }

        private static List<int> Kept<T>(IEnumerable<T> parts, Predicate<T> isDropped) => [.. parts.Select((p, i) => (p, i)).Where(p => !isDropped(p.p)).Select(p => p.i)];

        private static AnonymousFunctionExpressionSyntax? Lambda(ParameterSyntax parameter) =>
            parameter.Parent as LambdaExpressionSyntax ?? (parameter.Parent as ParameterListSyntax)?.Parent as AnonymousFunctionExpressionSyntax;

        // Whether `delegate { }` would mean the same here: another overload may fit as well, and `var` has only the list to go by.
        private bool WorksWithoutList(AnonymousMethodExpressionSyntax node, IMethodSymbol method)
        {
            if (node.ParameterList is null || method.Parameters.Any(p => p.RefKind == RefKind.Out)) return false;
            SyntaxNode at = node;
            while (at.Parent is ParenthesizedExpressionSyntax or ConditionalExpressionSyntax or SwitchExpressionArmSyntax or SwitchExpressionSyntax) at = at.Parent;
            if (at.Parent is ArgumentSyntax { Parent.Parent: { } call })
            {
                return call is InvocationExpressionSyntax or ObjectCreationExpressionSyntax && this.model.GetSymbolInfo(call).Symbol is { } called
                    && SymbolEqualityComparer.Default.Equals(called, this.model.GetSpeculativeSymbolInfo(call.SpanStart, call.ReplaceNode(node, node.WithParameterList(null)), SpeculativeBindingOption.BindAsExpression).Symbol);
            }
            // Only where something else than the code itself says which delegate it becomes.
            var isTold = at.Parent is CastExpressionSyntax or AssignmentExpressionSyntax { Left: not DeclarationExpressionSyntax and not IdentifierNameSyntax { Identifier.ValueText: "_" } } || at.Parent is EqualsValueClauseSyntax { Parent.Parent: not VariableDeclarationSyntax { Type.IsVar: true } }
                || (at.Parent is ReturnStatementSyntax or ArrowExpressionClauseSyntax && this.model.GetEnclosingSymbol(at.SpanStart) is IMethodSymbol { MethodKind: not MethodKind.AnonymousFunction });
            return isTold && this.model.GetTypeInfo(node).ConvertedType is { TypeKind: TypeKind.Delegate };
        }

        private static bool IsNameOf(SyntaxNode node)
        {
            while (node.Parent is MemberAccessExpressionSyntax) node = node.Parent;
            return node.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } };
        }

        // `M(int a, ct) => inner.M(a, ct)` alone does not make ct used: some implementation has to read it.
        private bool PassedToItself(SimpleNameSyntax node, IParameterSymbol parameter)
        {
            if (parameter.ContainingSymbol is not IMethodSymbol method || node.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } list } argument) return false;
            if (this.model.GetSymbolInfo(call).Symbol is not IMethodSymbol target || target.Name != method.Name || target.Arity != method.Arity || target.Parameters.Length != method.Parameters.Length || !Related(target.ContainingType, method.ContainingType)) return false;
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
            if (symbol is IMethodSymbol { Name: "op_Equality" or "op_Inequality" or "Equals" or "GetHashCode" } compares && Names.ByCompiler(compares) && Names.IsRecord(compares.ContainingType)) this.reach.Looks.At(Flow.Compared, compares.ContainingType);
            else if (symbol is IMethodSymbol { IsGenericMethod: false, ContainingType: { IsGenericType: true } many } finds && Frameworks.Compares(finds, "")) 
                // The keys of a `Dictionary<K, V>` are a type inside it, and have no type argument of their own.
                this.reach.Looks.At(Flow.Compared, many.TypeArguments is [var one, ..] ? one : Reach.Element(many));
            symbol = Canonical(symbol);
            if (symbol is IArrayTypeSymbol or IPointerTypeSymbol or IDynamicTypeSymbol) return;
            if (!this.names.IsOurs(symbol)) return;
            // Recursion and self-mention do not keep a symbol alive.
            if (symbol is IMethodSymbol or INamedTypeSymbol && this.inside.Contains(symbol, SymbolEqualityComparer.Default))
            {
                // A static factory inside the type still creates it.
                if (symbol is INamedTypeSymbol && (use & Use.Create) != 0) this.usage.Add(symbol, Use.Create);
                return;
            }
            this.usage.Add(symbol, use | Use.Mention);
            // The language demands these in pairs.
            if (symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } && Pairs.TryGetValue(symbol.Name, out var other))
            {
                foreach (var twin in symbol.ContainingType.GetMembers(other)) this.usage.Add(twin, use | Use.Mention);
            }
            // Using a member uses its type, unless the use is inside that type.
            for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
            {
                if (!this.inside.Contains(type, SymbolEqualityComparer.Default)) this.usage.Add(type, Use.Mention);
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
                    if (assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression)) return Use.Read | Use.Write;
                    return Use.Write | (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ? Use.None : Use.Subscribe) | (Discarded(assignment) ? Use.None : Use.Read);
                // `[A(X = 1)]`. The language demands a getter as well.
                case NameEqualsSyntax { Parent: AttributeArgumentSyntax }:
                    return Use.Write | Use.Subscribe;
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
                    case LambdaExpressionSyntax lambda: return this.model.GetSymbolInfo(lambda).Symbol is IMethodSymbol target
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
