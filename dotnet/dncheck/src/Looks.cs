using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DnCheck;

/// <summary>Somebody looks at a value as a whole, and this says which members that reads. Where only a caller knows the type, it writes down the half that is known here, for <see cref="Flow"/>.</summary>
internal sealed class Looks(SemanticModel model, Names names, Usage usage)
{
    private readonly Dictionary<(string What, string? From), HashSet<ITypeSymbol>> seen = [];
    private readonly HashSet<string> named = new(StringComparer.Ordinal);
    private readonly Dictionary<ITypeParameterSymbol, bool> labels = new(SymbolEqualityComparer.Default);

    /// <summary>This happens to a value.</summary>
    /// <param name="type">Its type, where that is not what the code itself says: before it became an `object`.</param>
    public void At(string what, ExpressionSyntax value, ITypeSymbol? type = null)
    {
        if (this.Given(value) is { } parameter) this.Mark(names.Of(parameter)!, what, null);
        else this.At(what, type ?? model.GetTypeInfo(value).Type);
    }

    /// <summary>This happens to a value of this type.</summary>
    public void At(string what, ITypeSymbol? type) => this.Follow(what, type, null);

    private void Mark(string of, string what, string? from)
    {
        if (from is null) usage.Add(Flow.Mark(of, what), Use.Read);
        else usage.Leads(from, Flow.Mark(of, what));
    }

    private void Read(ISymbol member, string? from)
    {
        if (from is null) usage.Add(member, member is IMethodSymbol ? Use.Call | Use.ResultUsed | Use.Mention | Use.Framework : Use.Read | Use.Framework);
        else if (names.Of(member) is { } name) usage.Leads(from, name);
    }

    // From is what has to happen first. Without it this happens in any case.
    private void Follow(string what, ITypeSymbol? type, string? from)
    {
        if (type is null || Depth(type) > 6) return;
        if (type.SpecialType == SpecialType.System_Object && what is Flow.Shown or Flow.Real) this.Mark(Flow.Bag, Flow.Shown, from);
        if (type is ITypeParameterSymbol)
        {
            if (names.Of(type) is { } parameter) this.Mark(parameter, what, from);
            return;
        }
        // One name for all that is in it, so that each type is written down once.
        if (from is not null && type is INamedTypeSymbol { IsGenericType: false } && names.Of(type) is { } simple && Flow.Mark(simple, what) is var own && own != from)
        {
            usage.Leads(from, own);
            from = own;
        }
        if (!this.seen.TryGetValue((what, from), out var types)) this.seen[(what, from)] = types = new(SymbolEqualityComparer.Default);
        if (!types.Add(type)) return;
        // Behind it can stand another type, see Widen.
        if (from is null && type is INamedTypeSymbol { TypeKind: TypeKind.Interface or TypeKind.Class, IsSealed: false } && names.IsOurs(type) && (what == Flow.Real || Flow.OfValues.Contains(what)) && this.Plain(type) is { } open) this.Mark(open, what, null);
        switch (what)
        {
            case Flow.Shown: this.Shown(type, from); break;
            case Flow.Real when Reach.Element(type) is { } element: this.Follow(Flow.Real, element, from); break;
            case Flow.Real: this.Shown(type, from); break;
            case Flow.Fields: foreach (var field in type.GetMembers().Where(m => m is IFieldSymbol { DeclaredAccessibility: Accessibility.Public } && names.IsOurs(m))) this.Read(field, from); break;
            case Flow.Printed: this.Printed(type, from); break;
            case Flow.Compared: this.Compared(type, from); break;
            case Flow.Passed: this.Passed(type, from); break;
            default: this.One(type, Flow.One(what), from); break;
        }
    }

    private void One(ITypeSymbol type, string? name, string? from)
    {
        for (var t = type; name is not null && t is not null && names.IsOurs(t); t = t.BaseType)
        {
            foreach (var member in t.GetMembers(name)) this.Read(member, from);
        }
    }

    /// <summary>`Animal one = cat;`: from here on the code does not say what it is. What a library had filled is read where somebody hands on an `Animal`; an `object` can go anywhere.</summary>
    public void Widen(ExpressionSyntax? value)
    {
        if (value is null) return;
        // A parameter that its method puts away. What the method itself does with it is known.
        if (value.Parent is EqualsValueClauseSyntax or AssignmentExpressionSyntax or ReturnStatementSyntax or ArrowExpressionClauseSyntax or YieldStatementSyntax or ArgumentSyntax or InitializerExpressionSyntax or ExpressionElementSyntax or ConditionalExpressionSyntax or SwitchExpressionArmSyntax or BinaryExpressionSyntax or AnonymousFunctionExpressionSyntax
            && this.Given(value) is { } parameter && Reach.IsObject(parameter)) this.At(Flow.Passed, value);
        var info = model.GetTypeInfo(value);
        if (info.ConvertedType is INamedTypeSymbol { DelegateInvokeMethod: { } asked } && value is not AnonymousFunctionExpressionSyntax && model.GetSymbolInfo(value).Symbol is IMethodSymbol given) this.Widen(given.ReturnType, asked.ReturnType);
        else this.Widen(info.Type, info.ConvertedType);
        if (info.ConvertedType?.SpecialType == SpecialType.System_Object && value.Parent is InitializerExpressionSyntax or ExpressionElementSyntax or ArgumentSyntax or AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax or ImplicitElementAccessSyntax }) this.IntoBag(value);
    }

    // It is read there when a bag becomes JSON somewhere.
    private void IntoBag(ExpressionSyntax value)
    {
        var bag = value.Parent switch
        {
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax add } } => add.Expression,
            AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax at } => at.Expression,
            _ => null,
        };
        if (bag is not null && model.GetSymbolInfo(bag).Symbol is IFieldSymbol { DeclaredAccessibility: Accessibility.Private } field && IsOnlyFilled(field)) return;
        if (this.IsForACall(value)) return;
        if ((this.Given(value) is { } parameter ? names.Of(parameter) : this.Name(model.GetTypeInfo(value).Type)) is { } given) usage.Leads(Flow.Mark(Flow.Bag, Flow.Shown), Flow.Mark(given, Flow.Real));
    }

    // `method.Invoke(handler, [order])`: the array ends there, and what the method does with an order is in its own code.
    private bool IsForACall(ExpressionSyntax value)
    {
        SyntaxNode? array = value.Parent switch
        {
            ExpressionElementSyntax { Parent: CollectionExpressionSyntax all } => all,
            InitializerExpressionSyntax { Parent: ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax } all => all.Parent,
            _ => null,
        };
        // The first argument can be an array as well, and that one is the object itself.
        return array?.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call } argument && model.GetOperation(argument) is IArgumentOperation { Parameter.Name: "parameters" } && model.GetSymbolInfo(call).Symbol is IMethodSymbol { Name: "Invoke", ContainingType: { Name: "MethodBase" or "MethodInfo" or "ConstructorInfo", ContainingNamespace: { Name: "Reflection", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } } };
    }

    // `this.kept.Add(one)` and `this.kept.Count`, and nobody ever looks at what is in it.
    private static bool IsOnlyFilled(IFieldSymbol field) => field.ContainingType.DeclaringSyntaxReferences.SelectMany(t => t.GetSyntax().DescendantNodes()).OfType<IdentifierNameSyntax>().Where(n => n.Identifier.ValueText == field.Name)
        .Select(n => n.Parent is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } own ? (ExpressionSyntax)own : n)
        .All(n => n.Parent is ElementAccessExpressionSyntax { Parent: AssignmentExpressionSyntax set } at ? set.Left == at
            : n.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Add" or "TryAdd" or "Enqueue" or "Push" or "Insert" or "Count" or "Clear" } use && use.Expression == n);

    /// <summary>`[.. shapes]` in a list of `object`.</summary>
    public void IntoBag(ITypeSymbol? type, ITypeSymbol? to)
    {
        if (to?.SpecialType == SpecialType.System_Object && this.Name(type) is { } name) usage.Leads(Flow.Mark(Flow.Bag, Flow.Shown), Flow.Mark(name, Flow.Real));
    }

    /// <summary>`if (row is IAudited one) Insert(one);`: when somebody hands on an `IAudited`, it can be this row.</summary>
    public void Asked(ITypeSymbol? type, ITypeSymbol? to, ExpressionSyntax? value)
    {
        // `one is { } it` with an `object one`: it still can be anything, and `it` can go anywhere.
        if (to?.SpecialType == SpecialType.System_Object && value is not null && this.Given(value) is not null) this.At(Flow.Passed, value);
        if (type is null || to is not { IsSealed: false, TypeKind: TypeKind.Interface or TypeKind.Class } || !names.IsOurs(to) || model.Compilation.HasImplicitConversion(type, to)) return;
        if ((value is not null && this.Given(value) is { } parameter ? names.Of(parameter) : this.Name(type)) is not { } name) return;
        foreach (var from in AsWritten(to).Select(this.Name).OfType<string>().SelectMany(w => Flow.OfValues, Flow.Mark)) usage.Leads(from, Flow.Mark(name, Flow.Passed));
    }

    /// <summary>`[JsonDerivedType(typeof(Dog))] class Pet`.</summary>
    public void Derived(ITypeSymbol of, ITypeSymbol derived)
    {
        if (this.Name(of) is { } above && this.Name(derived) is { } name) usage.Leads(Flow.Mark(above, Flow.Shown), Flow.Mark(name, Flow.Shown));
    }

    public void Widen(ITypeSymbol? type, ITypeSymbol? to)
    {
        if (type is null || to is null || SymbolEqualityComparer.Default.Equals(type, to)) return;
        var lost = this.Ours(type).Except(this.Ours(to), SymbolEqualityComparer.Default).OfType<ITypeSymbol>().ToList();
        if (lost.Count == 0 || model.Compilation.ClassifyConversion(type, to) is not ({ IsReference: true } or { IsBoxing: true }) || !model.Compilation.HasImplicitConversion(type, to)) return;
        foreach (var one in lost)
        {
            // Of a `CountStore<Order>` as an `IStore<Order>` everybody still knows what is in it.
            var inside = one is INamedTypeSymbol named ? named.TypeArguments.SelectMany(this.Ours).ToList() : [];
            if (inside.Count == 0 || inside.Exists(i => lost.Contains(i, SymbolEqualityComparer.Default))) this.Widen(one, this.Ours(to).Where(w => model.Compilation.HasImplicitConversion(one, w)).SelectMany(AsWritten).Select(this.Name).OfType<string>().ToList());
        }
    }

    // In the class itself, `this` is an `Entity<TId>` and not an `Entity<int>`.
    private static IEnumerable<ITypeSymbol> AsWritten(ITypeSymbol type) => type is INamedTypeSymbol { IsGenericType: true, OriginalDefinition: var written } && !SymbolEqualityComparer.Default.Equals(type, written) ? [type, written] : [type];

    /// <summary>A member of an interface that maybe nobody of ours implements, because a library does.</summary>
    public void Unseen(IMethodSymbol declared)
    {
        foreach (var name in declared.Parameters.Where(IsOpen).Select(names.Of).OfType<string>()) usage.Add(Flow.Mark(name, Flow.Unseen), Use.Read);
    }

    private void Widen(ITypeSymbol one, List<string> wider)
    {
        if (wider.Count == 0 || this.Name(one) is not { } name) this.Follow(Flow.Passed, one, null);
        else foreach (var from in wider.SelectMany(w => Flow.OfValues, Flow.Mark)) usage.Leads(from, Flow.Mark(name, Flow.Passed));
    }

    // An `ILogger<Order>` only carries the name of the order, and nobody gets one out of it. What a package keeps inside, nobody knows.
    private IEnumerable<ITypeSymbol> Contents(INamedTypeSymbol type) => names.IsOurs(type) || usage.IsPackage(type) ? type.TypeArguments : type.TypeArguments.Where((_, i) => !this.IsLabel(type.OriginalDefinition, i));

    private bool IsLabel(INamedTypeSymbol type, int index)
    {
        // A nested `Dictionary<K, V>.Enumerator` has the parameters of the type around it.
        if (index >= type.TypeParameters.Length) return false;
        var of = type.TypeParameters[index];
        if (this.labels.TryGetValue(of, out var known)) return known;
        var bases = type.AllInterfaces.ToList();
        for (var t = type.BaseType; t is not null; t = t.BaseType) bases.Add(t);
        return this.labels[of] = !type.GetMembers().Any(m => m switch
        {
            IMethodSymbol method => Mentions(method.ReturnType, of) || method.Parameters.Any(p => Mentions(p.Type, of)),
            IPropertySymbol property => Mentions(property.Type, of),
            IFieldSymbol field => Mentions(field.Type, of),
            IEventSymbol one => Mentions(one.Type, of),
            _ => false,
        }) && !bases.Exists(b => b.TypeArguments.Where((a, i) => Mentions(a, of) && !this.IsLabel(b.OriginalDefinition, i)).Any());
    }

    // A delegate names types, but holds no object of them.
    private IEnumerable<ITypeSymbol> Ours(ITypeSymbol type) => type.TypeKind == TypeKind.Delegate ? [] : (type switch { IArrayTypeSymbol array => this.Ours(array.ElementType), INamedTypeSymbol named => this.Contents(named).SelectMany(this.Ours), _ => [] })
        .Concat(type is ITypeParameterSymbol || names.IsOurs(type) ? [type] : []);

    // System.Text.Json reads every public property, and those of the values it finds there. A converter may do anything.
    private void Shown(ITypeSymbol type, string? from)
    {
        if (Reach.Has(type, "JsonConverterAttribute")) return;
        if (Reach.Element(type) is { } element)
        {
            this.Follow(Flow.Shown, element, from);
            return;
        }
        if (type is not INamedTypeSymbol { SpecialType: SpecialType.None } named || (!names.IsOurs(type) && named.TypeArguments.IsEmpty)) return;
        for (var t = named; t is not null; t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(IsShown))
            {
                this.Read(property, from);
                if (Reach.Has(property, "JsonConverterAttribute")) continue;
                if (property.Type.SpecialType == SpecialType.System_Object && names.IsOurs(property)) this.Holds(property, from);
                else this.Follow(Flow.Shown, property.Type, from);
            }
        }
    }

    // `public object? Body { get; set; }`: whoever sets it knows what it is.
    private void Holds(IPropertySymbol property, string? from)
    {
        if (names.Of(property) is not { } name) return;
        this.Mark(name, Flow.Shown, from);
        if (Names.IsRecord(property.ContainingType) && property.ContainingType.InstanceConstructors.SelectMany(c => c.Parameters).FirstOrDefault(p => p.Name == property.Name) is { } positional) this.Mark(names.Of(positional.OriginalDefinition)!, Flow.Shown, from);
    }

    private static bool IsShown(IPropertySymbol property) => property is { IsStatic: false, GetMethod: not null, Parameters.IsEmpty: true }
        && (property.GetMethod.DeclaredAccessibility == Accessibility.Public || Reach.Has(property, "JsonIncludeAttribute"))
        // Any other condition looks at the value first.
        && !property.GetAttributes().Any(a => a.AttributeClass?.Name == "JsonIgnoreAttribute" && a.NamedArguments.All(n => n.Value.Value is 1));

    // The ToString that the compiler gives a record reads every public property and field.
    private void Printed(ITypeSymbol type, string? from)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            this.Follow(Flow.Printed, nullable.TypeArguments[0], from);
            return;
        }
        if (type is not INamedTypeSymbol named || !Names.IsRecord(named) || !names.IsOurs(type)) return;
        for (var t = named; t is not null && names.IsOurs(t); t = t.BaseType)
        {
            if (t.GetMembers("ToString").Concat(t.GetMembers("PrintMembers")).Any(m => !Names.ByCompiler(m))) return;
            foreach (var member in t.GetMembers().Where(m => m is IPropertySymbol { GetMethod: not null, Parameters.IsEmpty: true } or IFieldSymbol && m is { DeclaredAccessibility: Accessibility.Public, IsStatic: false }))
            {
                this.Read(member, from);
                this.Follow(Flow.Printed, (member as IPropertySymbol)?.Type ?? ((IFieldSymbol)member).Type, from);
            }
        }
    }

    // The comparison that the compiler gives a record looks at all that an object of it stores.
    private void Compared(ITypeSymbol type, string? from)
    {
        if (type is not INamedTypeSymbol named) return;
        if (named.IsAnonymousType)
        {
            foreach (var property in named.GetMembers().OfType<IPropertySymbol>()) this.Follow(Flow.Compared, property.Type, from);
        }
        if (named.IsTupleType || named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            foreach (var argument in named.TypeArguments) this.Follow(Flow.Compared, argument, from);
        }
        for (var t = named; t is not null && Names.IsRecord(t) && names.IsOurs(t); t = t.BaseType)
        {
            if (t.GetMembers("Equals").OfType<IMethodSymbol>().Any(m => !Names.ByCompiler(m) && m.Parameters is [var other] && SymbolEqualityComparer.Default.Equals(other.Type, t))) return;
            var fields = t.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic).ToList();
            foreach (var stored in fields.Where(f => !f.IsImplicitlyDeclared).Concat<ISymbol>(t.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic && p.GetMethod is { } get && (Names.ByCompiler(get) || fields.Exists(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p))))))
            {
                this.Read(stored, from);
                this.Follow(Flow.Compared, (stored as IPropertySymbol)?.Type ?? ((IFieldSymbol)stored).Type, from);
            }
        }
    }

    // With all that it holds.
    private void Passed(ITypeSymbol type, string? from)
    {
        if (Reach.Element(type) is { } element)
        {
            this.Follow(Flow.Passed, element, from);
            return;
        }
        if (type is INamedTypeSymbol { IsGenericType: true, TypeKind: not TypeKind.Delegate, Name: not "Expression" } holder && (names.IsOurs(holder) || Frameworks.IsOfNet(holder)))
        {
            foreach (var argument in this.Contents(holder)) this.Follow(Flow.Passed, argument, from);
        }
        if (names.Of(type) is not { } name) return;
        if (from is null) usage.Add(name, Use.Pass);
        else usage.Leads(from, name);
        for (var t = type; t is not null && names.IsOurs(t); t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic)) this.Follow(Flow.Passed, property.Type, from);
        }
    }

    // A parameter of a method of ours whose type only the caller knows.
    private IParameterSymbol? Given(ExpressionSyntax value)
    {
        while (value is ParenthesizedExpressionSyntax or CastExpressionSyntax or PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
            value = value switch { ParenthesizedExpressionSyntax p => p.Expression, CastExpressionSyntax c => c.Expression, _ => ((PostfixUnaryExpressionSyntax)value).Operand };
        return value is IdentifierNameSyntax && model.GetSymbolInfo(value).Symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: not MethodKind.AnonymousFunction } } parameter && IsOpen(parameter) && names.Of(parameter) is not null ? parameter : null;
    }

    private static bool IsOpen(IParameterSymbol parameter) => Reach.IsObject(parameter) || Libraries.Mentions(parameter.Type);

    private static bool Mentions(ITypeSymbol type, ITypeParameterSymbol of) => type switch
    {
        ITypeParameterSymbol => SymbolEqualityComparer.Default.Equals(type, of),
        IArrayTypeSymbol array => Mentions(array.ElementType, of),
        INamedTypeSymbol named => named.TypeArguments.Any(a => Mentions(a, of)),
        _ => false,
    };

    /// <summary>A call of a method of ours: the caller's half.</summary>
    public void Into(IMethodSymbol called, IParameterSymbol parameter, IOperation value)
    {
        var declared = parameter.OriginalDefinition;
        if (!IsOpen(declared) || names.Of(declared) is not { } at) return;
        foreach (var one in value is IArrayCreationOperation { Initializer: { } list } && Reach.IsObject(declared) ? list.ElementValues : [value])
        {
            var plain = Reach.Boxed(one);
            var given = plain.Syntax is ExpressionSyntax text ? this.Given(text) : null;
            var name = given is not null ? names.Of(given) : this.Name(plain.Type);
            if (name is null) continue;
            usage.Leads(at, name);
            foreach (var (of, bound) in Pairs(called).Where(p => Mentions(declared.Type, p.Of))) this.Bind(of, bound, given);
        }
    }

    /// <summary>`rows.Select(Ship)`: a method of ours that somebody else calls.</summary>
    public void Handle(IMethodSymbol called)
    {
        foreach (var parameter in called.Parameters.Where(p => Libraries.Mentions(p.OriginalDefinition.Type)))
        {
            if (names.Of(parameter.OriginalDefinition) is { } at && this.Name(parameter.Type) is { } name) usage.Leads(at, name);
            foreach (var (of, bound) in Pairs(called).Where(p => Mentions(parameter.OriginalDefinition.Type, p.Of))) this.Bind(of, bound, null);
        }
    }

    /// <summary>`letter.Value = order`, for a property whose type only the user of the class knows.</summary>
    public void Put(ISymbol member, ITypeSymbol declared, ExpressionSyntax value)
    {
        if (declared.SpecialType == SpecialType.System_Object)
        {
            var given = this.Given(value);
            if (names.Of(member.OriginalDefinition) is { } at && (given is not null ? names.Of(given) : this.Name(model.GetTypeInfo(value).Type)) is { } name) usage.Leads(at, name);
        }
        else this.Reached(member, declared);
    }

    /// <summary>`store.Rows.Add(order)`: this list belongs to generic code, and anybody can fill it.</summary>
    public void Reached(ISymbol member, ITypeSymbol declared)
    {
        foreach (var (of, bound) in Pairs(member.ContainingType).Where(p => Mentions(declared, p.Of))) this.Bind(of, bound, null);
    }

    /// <summary>`class OrderStore : Store&lt;Order>`, and `class JsonStore&lt;T> : IStore&lt;T>`, which does something for all who only know the interface.</summary>
    public void Inherits(INamedTypeSymbol type)
    {
        this.StandsFor(type);
        foreach (var (of, bound) in type.BaseType is { } parent ? Pairs(parent) : [])
        {
            this.Bind(of, bound, null);
            if (bound is ITypeParameterSymbol && names.Of(bound) is { } own && names.Of(of) is { } above) usage.Leads(own, above);
        }
        foreach (var (of, bound) in type.Interfaces.SelectMany(Pairs))
        {
            if (bound is ITypeParameterSymbol && names.Of(bound) is { } own && names.Of(of) is { } above) usage.Leads(own, above);
        }
    }

    // Who only knows the interface or the base class may still make one, or look at all that it really holds.
    private void StandsFor(INamedTypeSymbol type)
    {
        // A search can also ask for an attribute.
        var marks = type.GetAttributes().Select(a => a.AttributeClass).OfType<INamedTypeSymbol>().ToList();
        if (type is not { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false, IsStatic: false } || names.Of(type) is not { } self) return;
        var above = type.AllInterfaces.ToList();
        for (var t = type.BaseType; t is not null; t = t.BaseType) above.Add(t);
        var shows = above.Exists(names.IsOurs) && above.Prepend(type).Any(t => t.TypeKind != TypeKind.Interface && names.IsOurs(t) && t.GetMembers().OfType<IPropertySymbol>().Any(IsShown)) ? this.Name(type) : null;
        foreach (var name in above.Where(names.IsOurs).SelectMany(AsWritten).Select(this.Plain).OfType<string>())
        {
            if (shows is not null) usage.Leads(Flow.Mark(name, Flow.Real), Flow.Mark(shows, Flow.Real));
        }
        foreach (var name in above.Concat(marks).Where(names.IsOurs).SelectMany(AsWritten).Select(this.Plain).OfType<string>().Distinct())
        {
            foreach (var constructor in type.InstanceConstructors)
            {
                var how = Flow.Mark(name, Flow.HeirIsBuilt(constructor.Parameters.IsEmpty ? 1 : 2));
                usage.Leads(how, self);
                if (names.Of(constructor) is { } one) usage.Leads(how, one);
            }
        }
    }

    /// <summary>`(IPlugin)Activator.CreateInstance(type)`: which one is made only shows when the program runs.</summary>
    /// <param name="marks">1 the constructor without parameters, 2 the others.</param>
    public void MakesHeir(ITypeSymbol? type, int marks)
    {
        if (type is null || (type is ITypeParameterSymbol ? names.Of(type) is { } open ? Flow.Bound(open) : null : names.IsOurs(type) ? this.Plain(type) : null) is not { } name) return;
        foreach (var mark in new[] { 1, 2 }.Where(m => (marks & m) != 0)) usage.Add(Flow.Mark(name, Flow.HeirIsBuilt(mark)), Use.Read);
    }

    /// <summary>`Load&lt;Order>(text)`: what a framework does with the type parameter as such.</summary>
    public void Bind(ITypeParameterSymbol of, ITypeSymbol bound)
    {
        if (names.Of(of) is { } at && this.NameOfType(bound) is { } name) usage.Leads(Flow.Bound(at), Flow.Bound(name));
    }

    private void Bind(ITypeParameterSymbol of, ITypeSymbol bound, IParameterSymbol? given)
    {
        if (names.Of(of) is { } at && (given is not null && bound is ITypeParameterSymbol ? names.Of(given) : this.Name(bound)) is { } name) usage.Leads(at, name);
    }

    private static IEnumerable<(ITypeParameterSymbol Of, ITypeSymbol Bound)> Pairs(IMethodSymbol method) => method.OriginalDefinition.TypeParameters.Zip(method.TypeArguments).Concat(Pairs(method.ContainingType));

    private static IEnumerable<(ITypeParameterSymbol Of, ITypeSymbol Bound)> Pairs(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.ContainingType)
        {
            foreach (var pair in type.OriginalDefinition.TypeParameters.Zip(type.TypeArguments)) yield return pair;
        }
    }

    // The type of a value, with all that can follow for it.
    private string? Name(ITypeSymbol? type)
    {
        if (type is ITypeParameterSymbol) return names.Of(type);
        if (type is null || this.Plain(type) is not { } name) return null;
        if (!this.named.Add(name)) return name;
        foreach (var what in Flow.OfValues) this.Follow(what, type, Flow.Mark(name, what));
        return name;
    }

    // A type that a framework may make, with what it then makes inside.
    private string? NameOfType(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol) return names.Of(type);
        if (Depth(type) > 6 || this.Plain(type) is not { } name) return null;
        if (!this.named.Add(Flow.Bound(name))) return name;
        foreach (var inner in type is IArrayTypeSymbol array ? [array.ElementType] : ((INamedTypeSymbol)type).TypeArguments) this.Hold(name, inner);
        if (type is not INamedTypeSymbol own || !names.IsOurs(own)) return name;
        if (own.TypeKind == TypeKind.Enum)
        {
            foreach (var member in own.GetMembers().OfType<IFieldSymbol>().Select(names.Of).OfType<string>())
            {
                usage.Leads(Flow.Mark(Flow.Bound(name), Flow.Parsed), member);
                usage.Leads(Flow.Inside(name), Flow.Constructor(member));
            }
            return name;
        }
        usage.Leads(Flow.Inside(name), Flow.Constructor(Names.Hidden(name)));
        if (names.Of(own.OriginalDefinition) is { } self) usage.Leads(Flow.BuiltBy(name, 0), self);
        usage.Leads(Flow.BuiltBy(name, 4), Names.Hidden(name));
        foreach (var constructor in own.InstanceConstructors)
        {
            if (names.Of(constructor) is not { } one) continue;
            usage.Leads(Flow.Inside(name), Flow.Constructor(one));
            usage.Leads(Flow.BuiltBy(name, constructor.DeclaredAccessibility != Accessibility.Public ? 4 : constructor.Parameters.IsEmpty ? 1 : 2), one);
        }
        for (var t = own; t is not null && names.IsOurs(t); t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>().Where(p => p is { IsStatic: false, DeclaredAccessibility: Accessibility.Public })) this.Hold(name, property.Type);
        }
        return name;
    }

    private void Hold(string name, ITypeSymbol inner)
    {
        if (this.NameOfType(inner) is { } held) usage.Leads(Flow.Inside(name), Flow.Bound(held));
    }

    // `class Node<T> { Node<Node<T>>? Next; }` never ends.
    private static int Depth(ITypeSymbol type) => type switch { IArrayTypeSymbol array => 1 + Depth(array.ElementType), INamedTypeSymbol { TypeArguments: [_, ..] many } => 1 + many.Max(Depth), _ => 0 };

    // Nothing follows for a type of a library with none of ours in it.
    private string? Plain(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { IsGenericType: false } && names.Of(type) is { } simple) return simple;
        var parts = new List<string>();
        var isOurs = false;
        void Look(ITypeSymbol one)
        {
            if (one is ITypeParameterSymbol && names.Of(one) is { } parameter) parts.Add(parameter);
            isOurs |= names.IsOurs(one) || one is ITypeParameterSymbol;
            if (one is IArrayTypeSymbol array) Look(array.ElementType);
            else if (one is INamedTypeSymbol many) foreach (var argument in many.TypeArguments) Look(argument);
        }
        Look(type);
        return isOurs && type is INamedTypeSymbol or IArrayTypeSymbol ? $"~{string.Concat(parts)}{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}" : null;
    }
}
