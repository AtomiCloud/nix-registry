namespace DnCheck;

/// <summary>
/// Generic code of ours, and a method with a parameter of type `object`, says what happens to a value but not to which type. The callers say which type, but not what happens.
/// Each project writes down its half, and here both come together: what is done with the parameter is done with every type that a caller gives.
/// </summary>
internal static class Flow
{
    /// <summary>Somebody reads every property, as JSON does.</summary>
    public const string Shown = "shown";

    /// <summary>It becomes text, as `$"{value}"` does.</summary>
    public const string Printed = "printed";

    /// <summary>It is compared with another one.</summary>
    public const string Compared = "compared";

    /// <summary>A library gets it. What that library or another had filled is then read there.</summary>
    public const string Passed = "passed";

    /// <summary>`Enum.Parse&lt;T>(text)`: any of its members can come out.</summary>
    public const string Parsed = "parsed";

    /// <summary>Somebody reads every property of what it really is, also behind an interface or a base class.</summary>
    public const string Real = "real";

    /// <summary>What lies as an `object` in a list or a dictionary of .NET. Which one it is nobody can tell, so all of them share this name.</summary>
    public const string Bag = "~object";

    /// <summary>`typeof(Names).GetFields()`: the public fields are read.</summary>
    public const string Fields = "fields";

    /// <summary>A library gets it, unless there is code of ours that shows what happens.</summary>
    public const string Unseen = "unseen";

    private const string Made = "made:";
    private const string Has = "has:";
    private const string Built = "built:";
    private const string Heir = "heir:";

    public static readonly string[] OfValues = [Shown, Printed, Compared, Passed];

    /// <summary>That something happens to a value or a type.</summary>
    public static string Mark(string of, string what) => $"{of}!{what}";

    /// <summary>A type parameter as such, apart from the values that have its type: what holds for it holds also where nobody gives a value.</summary>
    public static string Bound(string of) => of + "?";

    /// <summary>What a type holds, for when a framework makes one from data.</summary>
    public static string Inside(string of) => of + "?in";

    /// <summary>A constructor, or a member of an enum, among these.</summary>
    public static string Constructor(string of) => "=" + of;

    /// <summary>A framework makes one.</summary>
    /// <param name="inside">How it makes what is inside.</param>
    public static string IsMade(Use how, Use inside) => $"{Made}{(int)how}:{(int)inside}";

    /// <summary>A container makes one.</summary>
    /// <param name="marks">Which constructors it can take, as in DynamicallyAccessedMemberTypes, and <see cref="Filled"/>.</param>
    public static string IsBuilt(int marks) => $"{Built}{marks & 15}";

    /// <summary>`typeof(T)`: JSON may set the properties as well.</summary>
    public const int Filled = 8;

    /// <summary>`(IPlugin)Activator.CreateInstance(type)`: one of those that implement this is made.</summary>
    /// <param name="mark">1 by the constructor without parameters, 2 by another.</param>
    public static string HeirIsBuilt(int mark) => $"{Heir}{mark}";

    /// <summary>The constructors that such a mark means, and with 0 the type itself.</summary>
    public static string BuiltBy(string of, int mark) => $"{of}?by{mark}";

    /// <summary>`typeof(T).GetProperty("Id")`: this one is read, and no other.</summary>
    public static string OneOf(string member) => Has + member;

    /// <summary>The name of that one.</summary>
    public static string? One(string what) => what.StartsWith(Has, StringComparison.Ordinal) ? what[Has.Length..] : null;

    /// <summary>All that follows, as uses of types and members.</summary>
    /// <param name="known">One name for what two projects declare in a file that they share.</param>
    public static List<(string Name, Use Use)> Follow(List<Sheet> sheets, Func<string, string> known)
    {
        var found = new List<(string, Use)>();
        var left = new Stack<string>(sheets.SelectMany(s => s.Uses.Keys).Where(n => n.Contains('!')).Select(Known));
        if (left.Count == 0) return found;
        var edges = sheets.SelectMany(s => s.Flows).Select(f => (From: Known(f.From), To: Known(f.To))).Distinct().ToLookup(f => f.From, f => f.To, StringComparer.Ordinal);
        // Who calls `IStore.Save` can reach what `JsonStore.Save` does.
        var contracts = sheets.SelectMany(s => s.Types).SelectMany(t => t.Contracts.Where(c => c.Contract.Length > 0).Select(c => (Of: c.Implementation, Is: c.Contract)).Concat(t.Members.Where(m => m.Overrides is not null).Select(m => (Of: m.Id, Is: m.Overrides!))))
            .Select(c => (Of: known(c.Of), Is: known(c.Is))).Distinct().ToLookup(c => c.Of, c => c.Is, StringComparer.Ordinal);
        var isDone = contracts.SelectMany(c => c).ToHashSet(StringComparer.Ordinal);
        var types = sheets.SelectMany(s => s.Types).DistinctBy(t => known(t.Self.Id)).ToList();
        var bases = types.Where(t => t.Base is not null).ToDictionary(t => known(t.Self.Id), t => known(t.Base!), StringComparer.Ordinal);
        var members = types.SelectMany(t => t.Members, (t, m) => (Of: known(t.Self.Id), Member: m)).ToLookup(m => m.Of, m => m.Member, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (left.TryPop(out var state))
        {
            if (!seen.Add(state)) continue;
            var at = state.LastIndexOf('!');
            var (of, what) = (state[..at], state[(at + 1)..]);
            if (what == Real) left.Push(Mark(of, Shown));
            if (what == Unseen && of.LastIndexOf('#') is > 0 and var end && !isDone.Contains(of[..end])) left.Push(Mark(of, Passed));
            var isHeir = what.StartsWith(Heir, StringComparison.Ordinal);
            if (isHeir && of.EndsWith('?')) left.Push(Mark(of[..^1], what));
            foreach (var to in edges[state])
            {
                if (isHeir) found.Add((to, Use.Create | Use.Call | Use.ResultUsed | Use.Mention));
                else if (to.Contains('!')) left.Push(to);
                else found.Add((to, what switch { Passed => Use.Pass, Parsed => Use.Mention | Use.Framework, _ => Use.Read | Use.Framework }));
            }
            foreach (var to in edges[of]) left.Push(Mark(to, what));
            if (what.StartsWith(Made, StringComparison.Ordinal)) MakeOne(of, what);
            if (what.StartsWith(Built, StringComparison.Ordinal)) BuildOne(of[..^1], int.Parse(what[Built.Length..], System.Globalization.CultureInfo.InvariantCulture));
            if (One(what) is { } one) ReadOne(of, one);
            if (!of.StartsWith('~') && of.LastIndexOf('#') is > 0 and var part)
            {
                foreach (var contract in contracts[of[..part]]) left.Push(Mark(contract + of[part..], what));
            }
        }
        return found;

        void ReadOne(string of, string member)
        {
            for (var type = of; type is not null; type = bases.GetValueOrDefault(type)) found.AddRange(members[type].Where(m => m.Name == member).Select(m => (m.Id, m.Kind == Kind.Method ? Use.Call | Use.ResultUsed | Use.Mention | Use.Framework : Use.Read | Use.Framework)));
        }

        void BuildOne(string type, int marks)
        {
            foreach (var made in edges[BuiltBy(type, 0)]) found.Add((made, Use.Create | Use.Mention));
            foreach (var to in new[] { 1, 2, 4 }.Where(m => (marks & m) != 0).SelectMany(m => edges[BuiltBy(type, m)])) found.Add((to, Use.Call | Use.ResultUsed | Use.Mention));
            if ((marks & Filled) == 0) return;
            for (var t = type; t is not null; t = bases.GetValueOrDefault(t)) found.AddRange(members[t].Where(m => m.Kind == Kind.Property).Select(m => (m.Id, Use.Write | Use.Framework)));
            foreach (var to in edges[Inside(type)].Where(e => !e.StartsWith('='))) left.Push(Mark(to, IsMade(Use.Fill, Use.Fill)));
        }

        void MakeOne(string of, string what)
        {
            var type = of[..^1];
            var how = what[Made.Length..].Split(':').Select(n => (Use)int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            if (!type.StartsWith('~') && !type.Contains('#')) found.Add((type, Use.Create | Use.Mention | how[0]));
            else foreach (var made in edges[BuiltBy(type, 0)]) found.Add((made, Use.Create | Use.Mention | how[0]));
            foreach (var to in edges[Inside(type)])
            {
                if (to.StartsWith('=')) found.Add((to[1..], Use.Call | Use.ResultUsed | Use.Mention));
                else left.Push(Mark(to, IsMade(how[1], how[1])));
            }
        }

        string Known(string name)
        {
            if (name[0] is '~') return name;
            var start = name[0] is '=' ? 1 : 0;
            var end = name.IndexOfAny(['!', '?']);
            return end < 0 ? name[..start] + known(name[start..]) : name[..start] + known(name[start..end]) + name[end..];
        }
    }
}
