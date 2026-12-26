namespace DnCheck;

/// <summary>
/// After an edit, only some findings can change: those in the edited projects, and those in projects that the edit began or stopped using. This finds them, and the few facts that decide them.
/// </summary>
internal static class Outside
{
    private const string Scan = "scan:";

    /// <summary>The project that a name belongs to. None for a local: nobody else can name it.</summary>
    public static string? OwnerOf(string id) => id.StartsWith(Scan, StringComparison.Ordinal) ? id[Scan.Length..id.LastIndexOf(':')] : id.IndexOf('|') is > 0 and var at ? id[..at] : null;

    /// <summary>For each project P and each other project X: what X does with P's symbols, with types that inherit from P's, and with members that can run when P's are called, wherever these are.</summary>
    /// <param name="around">Types of further projects, for what they say about these.</param>
    public static Dictionary<string, Dictionary<string, Sheet>> Inflows(Dictionary<string, Sheet> facts, IEnumerable<TypeSheet>? around = null)
    {
        var all = facts.Values.SelectMany(s => s.Types).Concat(around ?? []).ToList();
        var types = all.DistinctBy(t => t.Self.Id).ToDictionary(t => t.Self.Id, StringComparer.Ordinal);
        // From a member to what it overrides or implements. A type can say so about a member that it inherits: `class C : Base, I`, and Base knows nothing of I.
        var above = all.SelectMany(t => t.Contracts.Where(c => c.Contract.Length > 0).Select(c => (Of: c.Implementation, Is: c.Contract)).Concat(t.Members.Where(m => m.Overrides is not null).Select(m => (Of: m.Id, Is: m.Overrides!)))).Distinct().ToLookup(a => a.Of, a => a.Is, StringComparer.Ordinal);
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var wanting = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var kin = all.SelectMany(t => t.Scans.Select(s => Frameworks.Scan(OwnerOf(t.Self.Id)!, s)).Append(t.Self.Id).Select(id => (Id: id, Type: t))).ToLookup(k => k.Id, k => k.Type, StringComparer.Ordinal);
        var inflows = new Dictionary<string, Dictionary<string, Sheet>>(StringComparer.Ordinal);
        foreach (var (project, sheet) in facts)
        {
            foreach (var type in sheet.Types) foreach (var other in Wanting(type).Where(p => p != project)) From(other, project).Types.Add(type);
        }
        foreach (var (project, sheet) in facts)
        {
            foreach (var (id, use) in sheet.Uses)
            {
                if (OwnerOf(id) is not { } owner) continue;
                // A parameter belongs to its method: `method#p0`.
                foreach (var other in Above(id.LastIndexOf('#') is > 0 and var at ? id[..at] : id).Concat(kin[id].SelectMany(Wanting)).Append(owner).Where(p => p != project).Distinct()) From(other, project).Uses[id] = use;
            }
        }
        return inflows;

        Sheet From(string to, string from)
        {
            if (!inflows.TryGetValue(to, out var parts)) inflows[to] = parts = new(StringComparer.Ordinal);
            return parts.TryGetValue(from, out var part) ? part : parts[from] = new Sheet([], [], [], new(StringComparer.Ordinal), []);
        }

        // Whose members can lead to this one.
        HashSet<string> Above(string member)
        {
            if (owners.TryGetValue(member, out var known)) return known;
            owners[member] = known = new(StringComparer.Ordinal);
            foreach (var contract in above[member])
            {
                known.UnionWith(Above(contract));
                if (OwnerOf(contract) is { } owner) known.Add(owner);
            }
            return known;
        }

        // Whose findings can depend on this type, or on what is done with it: a framework that fills an object fills what it inherits too, and that can be what a contract asks for.
        HashSet<string> Wanting(TypeSheet type)
        {
            if (wanting.TryGetValue(type.Self.Id, out var known)) return known;
            wanting[type.Self.Id] = known = new(StringComparer.Ordinal);
            foreach (var contract in type.Contracts.Select(c => c.Contract).Where(c => c.Length > 0)) known.UnionWith(Above(contract).Append(OwnerOf(contract)!));
            foreach (var member in type.Members) known.UnionWith(Above(member.Id));
            if (type.Base is { } parent) known.UnionWith((types.TryGetValue(parent, out var next) ? Wanting(next) : []).Append(OwnerOf(parent)!));
            return known;
        }
    }

    /// <summary>Every project whose symbols these facts name.</summary>
    public static IEnumerable<string> Named(Sheet sheet) => sheet.Uses.Keys.Concat(sheet.Types.SelectMany(t => t.Contracts.SelectMany(c => new[] { c.Contract, c.Implementation }).Append(t.Base ?? "").Concat(t.Members.Select(m => m.Overrides ?? "")))).Select(OwnerOf).OfType<string>().Distinct();

    /// <summary>Every file that these facts can say something about.</summary>
    public static IEnumerable<string> Files(Sheet sheet) => sheet.Types.SelectMany(t => t.Members.Prepend(t.Self)).Concat(sheet.Inner).Select(m => m.Place.File).OfType<string>().Distinct();

    /// <summary>The look after an edit, at the projects that it reaches. For the files of these it says the same as a look at everything; elsewhere nothing changes.</summary>
    /// <param name="edited">The facts of what was compiled again, before and after.</param>
    /// <param name="facts">Facts as they were.</param>
    /// <param name="inflow">What each other project did with this one.</param>
    /// <param name="having">The projects that declared something in this file: a file that several have declares one thing for all of them.</param>
    /// <param name="counts">Whether a project belongs to this look, with or without the tests.</param>
    public static (HashSet<string> Reached, List<Finding> Findings) Look(string pass, Dictionary<string, (Sheet? Old, Sheet? New)> edited, Func<string, Sheet?> facts, Func<string, Dictionary<string, Sheet>> inflow, Func<string, IEnumerable<string>> having, Func<string, bool> counts)
    {
        var reached = Reached(edited, facts, inflow, having);
        var sheets = reached.Where(counts).Select(p => edited.TryGetValue(p, out var e) ? e.New : facts(p)).OfType<Sheet>().ToList();
        var files = sheets.SelectMany(Files).ToHashSet(StringComparer.Ordinal);
        sheets.AddRange(reached.SelectMany(inflow).Where(i => counts(i.Key) && !reached.Contains(i.Key)).Select(i => i.Value));
        return (reached, [.. DeadCode.Report(pass, sheets, Users.Nobody).Where(f => files.Contains(f.File))]);
    }

    /// <summary>The projects whose findings the edit can change.</summary>
    public static HashSet<string> Reached(Dictionary<string, (Sheet? Old, Sheet? New)> edited, Func<string, Sheet?> facts, Func<string, Dictionary<string, Sheet>> inflow, Func<string, IEnumerable<string>> having)
    {
        var reached = edited.Keys.ToHashSet(StringComparer.Ordinal);
        var sheets = edited.Values.SelectMany(e => new[] { e.Old, e.New }).OfType<Sheet>().ToList();
        // Who inherits from an edited type can say what its members implement.
        var around = edited.Keys.SelectMany(inflow).SelectMany(i => i.Value.Types).Concat(sheets.SelectMany(s => s.Types)).ToList();
        var left = new Stack<string>(edited.SelectMany(e => Changed(Said(e.Key, e.Value.Old), Said(e.Key, e.Value.New))).Concat(sheets.SelectMany(Files).Distinct().SelectMany(having)));
        // Who uses a type also uses what that type inherits from.
        while (left.TryPop(out var one))
        {
            if (!reached.Add(one) || facts(one) is not { } sheet) continue;
            // Another project's type can say that a member of this one is what a contract asks for.
            var contracts = inflow(one).Values.SelectMany(s => s.Types).SelectMany(t => t.Contracts).Where(c => OwnerOf(c.Implementation) == one).Select(c => OwnerOf(c.Contract)).OfType<string>();
            foreach (var next in Named(sheet).Concat(Files(sheet).SelectMany(having)).Concat(contracts)) left.Push(next);
        }
        return reached;

        Dictionary<string, byte[]> Said(string project, Sheet? sheet) => sheet is null ? [] : Inflows(new() { [project] = sheet }, around).ToDictionary(i => i.Key, i => i.Value[project].Bytes(), StringComparer.Ordinal);

        static IEnumerable<string> Changed(Dictionary<string, byte[]> old, Dictionary<string, byte[]> now) => old.Keys.Union(now.Keys).Where(p => !(old.TryGetValue(p, out var one) && now.TryGetValue(p, out var other) && one.AsSpan().SequenceEqual(other)));
    }
}
