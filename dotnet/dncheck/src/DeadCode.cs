namespace DnCheck;

/// <summary>Turns sheets into findings. Rule names follow JetBrains InspectCode, so results can be compared one to one.</summary>
internal sealed class DeadCode
{
    private const string Comment = "// ReSharper ";

    private readonly string pass;
    private readonly List<Sheet> sheets;
    private readonly Dictionary<string, Use> uses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> same = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Member> members = new(StringComparer.Ordinal);
    private readonly HashSet<string> created = new(StringComparer.Ordinal);
    private readonly HashSet<string> viaInterface = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> implementations = new(StringComparer.Ordinal);
    private readonly List<Finding> findings = [];

    private readonly Users.Answer users;

    // Nobody outside its own type can use what is looked at now.
    private bool isPrivate;

    private DeadCode(string pass, List<Sheet> sheets, Users.Answer users)
    {
        this.pass = pass;
        this.users = users;
        this.sheets = sheets;
        this.Join();
        foreach (var (name, use) in sheets.SelectMany(s => s.Uses)) this.Add(name, (Use)use);
        foreach (var (name, use) in Flow.Follow(sheets, this.Known)) this.Add(name, use);

        var types = new Dictionary<string, TypeSheet>(StringComparer.Ordinal);
        foreach (var type in sheets.SelectMany(s => s.Types)) types.TryAdd(this.Known(type.Self.Id), type);
        foreach (var type in sheets.SelectMany(s => s.Types)) this.ByFramework(type, types);
        foreach (var type in sheets.SelectMany(s => s.Types))
        {
            if (this.Has(type.Self.Id, Use.Create))
            {
                for (var t = type; t is not null; t = t.Base is { } b ? types.GetValueOrDefault(this.Known(b)) : null) this.created.Add(this.Known(t.Self.Id));
            }
            foreach (var member in type.Members)
            {
                this.members.TryAdd(this.Known(member.Id), member);
                if (member.Overrides is { } basis) this.Implements(basis, member.Id);
            }
            foreach (var (contract, implementation) in type.Contracts)
            {
                if (contract.Length > 0) this.Implements(contract, implementation);
                this.viaInterface.Add(this.Known(implementation));
            }
        }
    }

    /// <param name="pass">The name of this look at the code: with or without its tests.</param>
    /// <param name="users">Who else uses this code.</param>
    public static List<Finding> Report(string pass, List<Sheet> sheets, Users.Answer users)
    {
        var report = new DeadCode(pass, sheets, users);
        foreach (var type in sheets.SelectMany(s => s.Types)) report.Check(type);
        foreach (var member in sheets.SelectMany(s => s.Inner)) report.CheckInner(member);
        return report.findings;
    }

    // A file that two projects share declares one thing, under two names. So does an `_Imports.razor` for each page.
    private void Join()
    {
        var places = new Dictionary<(string, int, Kind), string>();
        foreach (var member in this.sheets.SelectMany(s => s.Types).SelectMany(t => t.Members.Prepend(t.Self)))
        {
            if (member.Place.File is not { } file || places.TryAdd((file, member.Place.Start, member.Kind), member.Id)) continue;
            var first = places[(file, member.Place.Start, member.Kind)];
            if (first == member.Id) continue;
            this.same[member.Id] = first;
        }
    }

    // A parameter belongs to its method, `method#p0`, as does a part of what it returns, and what is said of all private constructors to their type.
    private string Known(string name)
    {
        if (this.same.Count == 0) return name;
        var end = name.IndexOf('#', name.IndexOf('|') + 1);
        while (end >= 0 && end + 1 < name.Length && name[end + 1] is not ('p' or 't' or 'r')) end = name.IndexOf('#', end + 1);
        return this.same.TryGetValue(name, out var first) ? first
            : end > 0 && this.same.TryGetValue(name[..end], out var owner) ? owner + name[end..]
            : name;
    }

    private void Add(string name, Use use)
    {
        name = this.Known(name);
        this.uses[name] = this.uses.GetValueOrDefault(name) | use;
    }

    private Use Of(string name) => this.uses.GetValueOrDefault(this.Known(name));

    private bool Has(string name, Use use) => (this.Of(name) & use) != 0;

    private void ByFramework(TypeSheet type, Dictionary<string, TypeSheet> types)
    {
        if ((type.Self.Is.HasFlag(Is.Service) ? type.Scans.Append(Frameworks.Container) : type.Scans).Any(s => this.Has(Frameworks.Scan(type.Self.Id.Split('|')[0], s), Use.Call))) this.Add(type.Self.Id, Use.Create | Use.Mention);
        var isTracked = this.Has(type.Self.Id, Use.Track) || (this.Has(type.Self.Id, Use.Tell) && !this.Has(type.Self.Id, Use.Setting));
        var use = isTracked ? Use.Write | Use.Read | Use.Framework : this.Has(type.Self.Id, Use.Fill | Use.Give | Use.Tell) ? Use.Write | Use.Framework : Use.None;
        if (use == Use.None) return;
        if (this.Has(type.Self.Id, Use.Pass)) use |= Use.Read;
        var isWatched = this.Has(type.Self.Id, Use.Watch);
        // `order.Lines.Add(new Line { Sku = 1 })`: the session of the order stores the line.
        var isStored = isWatched && this.Has(type.Self.Id, Use.Made);
        for (var t = type; t is not null; t = t.Base is { } b ? types.GetValueOrDefault(this.Known(b)) : null)
        {
            foreach (var member in t.Members.Where(m => !m.Is.HasFlag(Is.Static)).Where(m => m.Kind == Kind.Property || (m.Kind == Kind.Field && m.Is.HasFlag(Is.Public) && this.Has(type.Self.Id, Use.Track | Use.Tell | Use.Give))))
                this.Add(member.Id, isStored || (isWatched && this.Has(member.Id, Use.Change)) ? use | Use.Read : use);
        }
    }

    private void Implements(string contract, string implementation)
    {
        contract = this.Known(contract);
        if (!this.implementations.TryGetValue(contract, out var list)) this.implementations[contract] = list = new(StringComparer.Ordinal);
        list.Add(this.Known(implementation));
    }

    // Every member that can run when this one is called.
    private IEnumerable<string> Bodies(string member)
    {
        member = this.Known(member);
        yield return member;
        if (!this.implementations.TryGetValue(member, out var list)) yield break;
        foreach (var body in list.SelectMany(this.Bodies)) yield return body;
    }

    private void Found(string rule, Place place, string message)
    {
        if (place.File is null || this.users.Skipped.Contains(place.File) || (!this.isPrivate && this.users.Used.Contains(place.File)) || this.IsDisabled(place, rule)) return;
        this.findings.Add(new Finding(this.pass, rule, place.File, place.Line, message));
    }

    // Honours the comments the old tool honours: `// ReSharper disable [once] Rule`, for the next line or until `// ReSharper restore Rule`.
    private bool IsDisabled(Place place, string rule)
    {
        if (this.sheets.Select(s => s.Comments.GetValueOrDefault(place.File!)).FirstOrDefault(c => c is not null) is not { } comments) return false;
        var off = false;
        foreach (var (line, text) in comments.TakeWhile(c => c.Line <= place.Line))
        {
            var words = text.Split(' ');
            if (words.Length < 2 || !(words.Contains("All") || words.Contains(rule))) continue;
            if (words[0] == "restore") off = false;
            else if (words[0] == "disable" && words[1] != "once") off = true;
            else if (words[0] == "disable" && line >= place.Line - 1) return true;
        }
        return off;
    }

    // In a block of comments each one counts as if it were the lowest.
    public static List<(int Line, string Words)> Comments(IEnumerable<string> lines)
    {
        List<string> all = [.. lines];
        var found = new List<(int, string)>();
        for (var i = 0; i < all.Count; i++)
        {
            var at = all[i].IndexOf(Comment, StringComparison.Ordinal);
            if (at < 0) continue;
            var last = i;
            while (IsComment(all[last]) && last + 1 < all.Count && IsComment(all[last + 1])) last++;
            found.Add((last + 1, string.Join(' ', all[i][(at + Comment.Length)..].Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))));
        }
        return found;
    }

    private static bool IsComment(string line) => line.TrimStart().StartsWith("//", StringComparison.Ordinal);

    private void Check(TypeSheet type)
    {
        var self = type.Self;
        // Unless a library that somebody outside starts could make one.
        this.isPrivate = self.Is.HasFlag(Is.Private) && type.Scans.Count == 0;
        if (self.Kind == Kind.Extension)
        {
            foreach (var member in type.Members) this.CheckMember(type, member);
            return;
        }
        var isOutside = self.Is.HasFlag(Is.Outside);
        var isAlive = isOutside || self.Is.HasFlag(Is.Host) || self.Is.HasFlag(Is.Entry);
        if ((this.Of(self.Id) & ~Use.Create) == Use.None && !isAlive)
            this.Found($"UnusedType.{Scope(self)}", self.Place, $"Type '{self.Name}' is never used");
        else if (self.Is.HasFlag(Is.Creatable) && !this.created.Contains(this.Known(self.Id)) && !isAlive)
            this.Found($"ClassNeverInstantiated.{Scope(self)}", self.Place, $"Class '{self.Name}' is never instantiated");

        this.CheckTypeParameters(self);
        foreach (var member in type.Members)
        {
            // A framework calls the public methods of such a type itself.
            if (isOutside && member.Kind == Kind.Method && member.Is.HasFlag(Is.Public)) continue;
            this.CheckMember(type, member);
        }
    }

    // As with parameters, what implements or overrides a method counts, and a method without any code here says nothing.
    private void CheckTypeParameters(Member member)
    {
        var bodies = member.Kind == Kind.Method ? this.Written(member) : [member];
        if (bodies.Count == 0) return;
        foreach (var (parameter, i) in member.TypeParameters.Select((p, i) => (p, i)))
        {
            if (bodies.TrueForAll(b => b.TypeParameters.Count <= i || this.Of(b.TypeParameters[i].Id) == Use.None))
                this.Found("UnusedTypeParameter", parameter.Place, $"Type parameter '{parameter.Name}' is never used");
        }
    }

    private void CheckMember(TypeSheet type, Member member)
    {
        if (member.Is.HasFlag(Is.Outside) || member.Is.HasFlag(Is.Entry)) return;
        // A library can take a private constructor, and a private property.
        this.isPrivate = member.Is.HasFlag(Is.Private) && member.Kind != Kind.Property && (member.Kind != Kind.Constructor || type.Self.Is.HasFlag(Is.Private)) && (type.Scans.Count == 0 || !type.Self.Is.HasFlag(Is.Private));
        var scope = Scope(member);
        var isContract = this.viaInterface.Contains(this.Known(member.Id)) || member.Is.HasFlag(Is.Override);
        var isBase = this.implementations.ContainsKey(this.Known(member.Id));
        var isRecord = type.Self.Is.HasFlag(Is.Record);
        var used = this.Of(member.Id);

        switch (member.Kind)
        {
            case Kind.Constructor:
                if (!member.Is.HasFlag(Is.Public) && this.Has(Names.Hidden(type.Self.Id), member.Parameters.Count == 0 ? Use.Call | Use.Mention : Use.Call)) used |= Use.Mention;
                if (used == Use.None && !isRecord && !type.Self.Is.HasFlag(Is.Host) && type.Constructors.Any(c => this.Has(c, Use.Call)))
                    this.Found($"UnusedMember.{scope}", member.Place, $"Constructor '{type.Self.Name}' is never used");
                // The compiler dictates what a string handler's constructor takes.
                if (!isRecord && !type.Self.Is.HasFlag(Is.StringHandler)) this.CheckParameters(member, "Local");
                break;

            case Kind.Method or Kind.Operator:
                if (isRecord && member.Name == "PrintMembers") return;
                if (isContract) return;
                if (used == Use.None)
                {
                    // JetBrains names no operator either: they come as a set, and are what a value type offers.
                    if (member.Kind != Kind.Operator) this.NeverUsed(member, scope, "Method");
                    this.CheckParameters(member, scope);
                    return;
                }
                if (!isBase && member.Kind == Kind.Method && ReturnIgnored(member, used))
                    this.Found($"UnusedMethodReturnValue.{scope}", member.Place, $"Return value of '{member.Name}' is never used");
                this.CheckParts(member);
                this.CheckParameters(member, scope);
                this.CheckTypeParameters(member);
                break;

            case Kind.Property:
                if (isContract) return;
                if (member.Is.HasFlag(Is.Positional))
                {
                    if ((used & Use.Read) == 0) this.Found($"NotAccessedPositionalProperty.{scope}", member.Place, $"Positional property '{member.Name}' is never read");
                    return;
                }
                if (used == Use.None) this.NeverUsed(member, scope, "Property");
                else this.CheckAccessors(member, scope);
                this.CheckParameters(member, scope);
                break;

            case Kind.EnumMember:
                if (used == Use.None) this.Found($"UnusedMember.{scope}", member.Place, $"Enum member '{member.Name}' is never used");
                break;

            case Kind.Field:
                if (used == Use.None) this.Found($"UnusedMember.{scope}", member.Place, $"Field '{member.Name}' is never used");
                else if ((used & (Use.Read | Use.Named)) == 0) this.Found($"NotAccessedField.{scope}", member.Place, $"Field '{member.Name}' is assigned but never read");
                else if ((used & Use.Write) == 0 && !member.Is.HasFlag(Is.Const) && !member.Is.HasFlag(Is.Initialized))
                    this.Found($"UnassignedField.{scope}", member.Place, $"Field '{member.Name}' is never assigned");
                break;

            case Kind.Event:
                if (!isContract && (used & (Use.Subscribe | Use.Named)) == 0) this.Found($"EventNeverSubscribedTo.{scope}", member.Place, $"Event '{member.Name}' is never subscribed to");
                break;
        }
    }

    private void NeverUsed(Member member, string scope, string kind)
    {
        if (this.Bodies(member.Id).Skip(1).Any(b => this.Of(b) != Use.None))
            this.Found($"UnusedMemberInSuper.{scope}", member.Place, $"{kind} '{member.Name}' is only used through its implementations");
        else
            this.Found($"UnusedMember.{scope}", member.Place, $"{kind} '{member.Name}' is never used");
    }

    // One of the two is used, here or in what overrides it, and the other one nowhere.
    private void CheckAccessors(Member property, string scope)
    {
        bool IsUsed(Use use) => this.Bodies(property.Id).Any(b => this.Has(b, use));
        if (!IsUsed(Use.Read | Use.Write) || IsUsed(Use.Named)) return;
        if (property.Is.HasFlag(Is.Auto))
        {
            if (property.Is.HasFlag(Is.Getter) && !IsUsed(Use.Read)) this.Found($"UnusedAutoPropertyAccessor.{scope}", property.Place, $"Getter of '{property.Name}' is never used");
            if (property.Is.HasFlag(Is.Setter) && !property.Is.HasFlag(Is.Initialized) && !IsUsed(Use.Write)) this.Found($"UnusedAutoPropertyAccessor.{scope}", property.Place, $"Setter of '{property.Name}' is never used");
        }
        foreach (var accessor in property.Accessors.Where(a => !IsUsed(a.Name == "get" ? Use.Read | Use.Subscribe : Use.Write)))
            this.Found($"UnusedMember.{Scope(accessor)}", accessor.Place, $"Accessor '{property.Name}.{accessor.Name}' is never used");
    }

    // Every call takes the tuple apart, and none takes this part.
    private void CheckParts(Member method)
    {
        var bodies = this.Bodies(method.Id).ToList();
        if (!bodies.Exists(b => this.Has(b, Use.Parts)) || bodies.Exists(b => this.Has(b, Use.ResultUsed | Use.Subscribe))) return;
        foreach (var (part, number) in method.Parts.Select((p, i) => (p, i)).Where(p => bodies.TrueForAll(b => this.Of(Names.Part(b, p.i)) == Use.None)))
            this.Found("UnusedTupleComponentInReturnValue", part.Place, $"Part {number + 1} of what '{method.Name}' returns, '{part.Name}', is never read");
    }

    private List<Member> Written(Member method) =>
        [.. this.Bodies(method.Id).Select(b => b == this.Known(method.Id) ? method : this.members.GetValueOrDefault(b)).OfType<Member>().Where(b => b.Is.HasFlag(Is.Body))];

    private void CheckParameters(Member method, string scope)
    {
        // Given to somebody as a delegate, and that says which parameters there are.
        if (this.Bodies(method.Id).Any(b => this.Has(b, Use.Subscribe)) && method.Kind != Kind.Property) return;
        var bodies = this.Written(method);
        if (bodies.Count == 0) return;
        for (var i = 0; i < method.Parameters.Count; i++)
        {
            var parameter = method.Parameters[i];
            if (parameter.Name.Trim('_').Length == 0) continue;
            if (bodies.All(b => b.Parameters.Count > i && !this.Has(b.Parameters[i].Id, Use.Read | Use.Write | Use.Named)))
                this.Found(method.Kind == Kind.Method && method.Is.HasFlag(Is.Partial) ? "UnusedParameterInPartialMethod" : $"UnusedParameter.{scope}", parameter.Place, $"Parameter '{parameter.Name}' is never used");
        }
    }

    private void CheckInner(Member member)
    {
        var used = this.Of(member.Id);
        this.isPrivate = true;
        if (member.Kind == Kind.LocalFunction)
        {
            if (used == Use.None)
            {
                this.Found("UnusedLocalFunction", member.Place, $"Local function '{member.Name}' is never used");
                return;
            }
            if (ReturnIgnored(member, used)) this.Found("UnusedLocalFunctionReturnValue", member.Place, $"Return value of '{member.Name}' is never used");
            this.CheckParameters(member, "Local");
            this.CheckTypeParameters(member);
            return;
        }
        if (member.Kind == Kind.Signature)
        {
            if (member.Parameters.TrueForAll(p => this.Of(p.Id) == Use.None)) this.Found("UnusedAnonymousMethodSignature", member.Place, "The parameter list of this 'delegate' is never used");
            return;
        }
        if (member.Name.Trim('_').Length == 0) return;
        if (member.Kind == Kind.LambdaParameter)
        {
            if (used == Use.None) this.Found("UnusedParameter.Local", member.Place, $"Lambda parameter '{member.Name}' is never used");
        }
        else if (used == Use.None) this.Found("UnusedVariable", member.Place, $"Local variable '{member.Name}' is never used");
        else if ((used & (Use.Read | Use.Named)) == 0) this.Found("NotAccessedVariable", member.Place, $"Local variable '{member.Name}' is assigned but never read");
    }

    private static string Scope(Member member) => member.Is.HasFlag(Is.Private) ? "Local" : "Global";

    private static bool ReturnIgnored(Member method, Use used) =>
        method.Is.HasFlag(Is.ReturnsValue) && (used & Use.Call) != 0 && (used & (Use.ResultUsed | Use.Parts)) == 0
        && ((used & Use.AwaitDiscarded) == 0 || method.Is.HasFlag(Is.Async));
}
