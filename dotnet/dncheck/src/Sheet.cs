using System.Text;

namespace DnCheck;

public sealed record Finding(string Pass, string Rule, string File, int Line, string Message);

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

    /// <summary>`x += 1` and the like: an event gets a listener, and a property calls its getter for it. A method becomes a delegate.</summary>
    Subscribe = 64,
    AwaitDiscarded = 128,
    Framework = 256,

    /// <summary>On a type: a framework sets every property, private ones too, which other projects cannot see.</summary>
    Fill = 512,

    /// <summary>On a type: a library sets and reads every property and public field that an object of it has.</summary>
    Track = 1024,

    /// <summary>`nameof(x)`: x is meant as a whole. No value goes in or out.</summary>
    Named = 2048,

    /// <summary>On a type: a library sets every property and public field and gives the object to our code, which has to read them.</summary>
    Give = 4096,

    /// <summary>On a type: our code hands an object of it to a library. What a library had filled is then read there.</summary>
    Pass = 8192,

    /// <summary>On a type: the library that gives it may keep an eye on it, as a database session does, and store what our code changes.</summary>
    Watch = 16384,

    /// <summary>Our code changes it after the object was made.</summary>
    Change = 32768,

    /// <summary>On a type: .NET's settings fill it.</summary>
    Setting = 65536,

    /// <summary>On a type: a library is told of it and does not say what for. It may show every property to somebody, but of a setting it can only show what there is to set.</summary>
    Tell = 131072,

    /// <summary>On a type: our own code makes one with `new`.</summary>
    Made = 524288,

    /// <summary>On a method that gives back a tuple: here somebody takes only parts of it, and those are named apart.</summary>
    Parts = 262144,
}

/// <summary>What the rules need to know about a declaration.</summary>
[Flags]
internal enum Is
{
    None = 0,

    /// <summary>It, or a type around it, is private.</summary>
    Private = 1,

    /// <summary>An attribute says that something outside this code uses it.</summary>
    Outside = 2,

    /// <summary>The program starts here.</summary>
    Entry = 4,
    Record = 8,
    StringHandler = 16,

    /// <summary>A class that code could create.</summary>
    Creatable = 32,

    /// <summary>A record's positional property.</summary>
    Positional = 64,
    Public = 128,

    /// <summary>It overrides something, here or in a library.</summary>
    Override = 256,
    ReturnsValue = 512,
    Async = 1024,

    /// <summary>It has code of its own, so its parameters could be read.</summary>
    Body = 2048,
    Auto = 4096,
    Getter = 8192,
    Setter = 16384,
    Initialized = 32768,
    Const = 65536,

    /// <summary>A type with a member that something outside this code uses, such as a test class.</summary>
    Host = 131072,

    /// <summary>It belongs to the type and not to each object of it.</summary>
    Static = 262144,

    /// <summary>Declared in one part of its type and written in another.</summary>
    Partial = 524288,

    /// <summary>A class that implements an interface of this code, so a container can register it as that.</summary>
    Service = 1048576,
}

internal enum Kind
{
    Type,
    Extension,
    Method,
    Operator,
    Constructor,
    Property,
    Field,
    EnumMember,
    Event,
    Local,
    LocalFunction,
    LambdaParameter,

    /// <summary>The parameter list of a `delegate (int a) { }` that would compile without it.</summary>
    Signature,
}

/// <param name="File">Null for code that no person wrote.</param>
internal readonly record struct Place(string? File, int Line, int Start);

internal sealed record Parameter(string Id, string Name, Place Place);

/// <summary>One declaration. <paramref name="Overrides"/> is set only when the other member is ours as well.</summary>
internal sealed record Member(Kind Kind, string Id, string Name, Is Is, Place Place, string? Overrides, List<Parameter> Parameters, List<Parameter> TypeParameters)
{
    /// <summary>Of a property that is more than a field: `get`, and `set` or `init`.</summary>
    public List<Member> Accessors { get; init; } = [];

    /// <summary>Of a method that gives back a tuple.</summary>
    public List<Parameter> Parts { get; init; } = [];
}

/// <param name="Constructors">All of them, also those nobody wrote.</param>
/// <param name="Contracts">Interface members and what implements them. The first is empty when a library declares it.</param>
/// <param name="Scans">What a library that searches the assembly would create it as.</param>
internal sealed record TypeSheet(Member Self, string? Base, List<string> Constructors, List<(string Contract, string Implementation)> Contracts, List<string> Scans, List<Member> Members);

/// <summary>
/// All that is known about one project for one framework, apart from every other: what it declares, what it does with
/// each symbol, and its lint findings. Dead code follows from all sheets together, so an edit costs one new sheet.
/// </summary>
/// <param name="Inner">Locals, lambda parameters and local functions.</param>
/// <param name="Comments">The `// ReSharper` comments of each file: line and words.</param>
internal sealed record Sheet(List<Finding> Lint, List<TypeSheet> Types, List<Member> Inner, Dictionary<string, int> Uses, Dictionary<string, List<(int Line, string Words)>> Comments)
{
    /// <summary>What the compiler read: a source by its checksum, a library by its version, and a file that a comment includes.</summary>
    public List<(string How, string Path, string Sum)> Read { get; init; } = [];

    // Counted up with every change of what is written and how, so that facts of another dncheck are made again and not misread.
    // One that does not know of this number takes it for the count of the texts, and then the file is too short for it.
    private const int Format = 1_000_003;

    /// <summary>What is done with the first is done with the second. See <see cref="Flow"/>.</summary>
    public List<(string From, string To)> Flows { get; init; } = [];

    /// <summary>All that the project's code is in, with the pages that the compiler only sees as generated code.</summary>
    public IEnumerable<string> Files() => this.Read.Select(r => r.Path).Concat(this.Types.SelectMany(t => t.Members.Prepend(t.Self)).Concat(this.Inner).Select(m => m.Place.File).OfType<string>()).Distinct();

    /// <summary>How a library is told apart: by the number that the compiler gives each version.</summary>
    public const string Version = "version";

    public void Save(string path) => File.WriteAllBytes(path, this.Bytes());

    /// <summary>The same facts are the same bytes.</summary>
    public byte[] Bytes()
    {
        var texts = new Dictionary<string, int>(StringComparer.Ordinal);
        using var body = new MemoryStream();
        using (var to = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true)) this.Write(to, texts);
        using var all = new MemoryStream();
        using (var to = new BinaryWriter(all, Encoding.UTF8))
        {
            to.Write(Format);
            to.Write(texts.Count);
            foreach (var text in texts.OrderBy(t => t.Value)) to.Write(text.Key);
            to.Write(body.GetBuffer(), 0, (int)body.Length);
        }
        return all.ToArray();
    }

    private void Write(BinaryWriter to, Dictionary<string, int> texts)
    {
        // 0 is null.
        void Text(string? text)
        {
            if (text is null) to.Write7BitEncodedInt(0);
            else
            {
                if (!texts.TryGetValue(text, out var at)) texts[text] = at = texts.Count;
                to.Write7BitEncodedInt(at + 1);
            }
        }
        void All<T>(IReadOnlyCollection<T> list, Action<T> write)
        {
            to.Write7BitEncodedInt(list.Count);
            foreach (var item in list) write(item);
        }
        void At(Place place)
        {
            Text(place.File);
            to.Write7BitEncodedInt(place.Line);
            to.Write7BitEncodedInt(place.Start);
        }
        void OfParameter(Parameter p)
        {
            Text(p.Id);
            Text(p.Name);
            At(p.Place);
        }
        void OfMember(Member m)
        {
            to.Write((byte)m.Kind);
            Text(m.Id);
            Text(m.Name);
            to.Write7BitEncodedInt((int)m.Is);
            At(m.Place);
            Text(m.Overrides);
            All(m.Parameters, OfParameter);
            All(m.TypeParameters, OfParameter);
            All(m.Accessors, OfMember);
            All(m.Parts, OfParameter);
        }

        All(this.Read, r =>
        {
            Text(r.How);
            Text(r.Path);
            Text(r.Sum);
        });
        All(this.Flows, f =>
        {
            Text(f.From);
            Text(f.To);
        });
        All(this.Lint, f =>
        {
            Text(f.Rule);
            Text(f.File);
            to.Write7BitEncodedInt(f.Line);
            Text(f.Message);
        });
        All(this.Types, t =>
        {
            OfMember(t.Self);
            Text(t.Base);
            All(t.Constructors, Text);
            All(t.Contracts, c =>
            {
                Text(c.Contract);
                Text(c.Implementation);
            });
            All(t.Scans, Text);
            All(t.Members, OfMember);
        });
        All(this.Inner, OfMember);
        All([.. this.Uses.OrderBy(u => u.Key, StringComparer.Ordinal)], (KeyValuePair<string, int> u) =>
        {
            Text(u.Key);
            to.Write7BitEncodedInt(u.Value);
        });
        All(this.Comments, c =>
        {
            Text(c.Key);
            All(c.Value, l =>
            {
                to.Write7BitEncodedInt(l.Line);
                Text(l.Words);
            });
        });
    }

    public static Sheet Load(Stream facts)
    {
        using var from = new BinaryReader(facts);
        if (from.ReadInt32() != Format) throw new InvalidDataException("another dncheck has written these facts");
        var texts = new string[from.ReadInt32()];
        for (var i = 0; i < texts.Length; i++) texts[i] = from.ReadString();

        string? Maybe() => from.Read7BitEncodedInt() is > 0 and var at ? texts[at - 1] : null;
        string Text() => Maybe()!;
        int Number() => from.Read7BitEncodedInt();
        List<T> All<T>(Func<T> read)
        {
            var list = new List<T>(Number());
            for (var left = list.Capacity; left > 0; left--) list.Add(read());
            return list;
        }
        Place At() => new(Maybe(), Number(), Number());
        Parameter OfParameter() => new(Text(), Text(), At());
        Member OfMember() => new((Kind)from.ReadByte(), Text(), Text(), (Is)Number(), At(), Maybe(), All(OfParameter), All(OfParameter)) { Accessors = All(OfMember), Parts = All(OfParameter) };

        var read = All(() => (Text(), Text(), Text()));
        var flows = All(() => (Text(), Text()));
        return new Sheet(
            All(() => new Finding("lint", Text(), Text(), Number(), Text())),
            All(() => new TypeSheet(OfMember(), Maybe(), All(Text), All(() => (Text(), Text())), All(Text), All(OfMember))),
            All(OfMember),
            All(() => KeyValuePair.Create(Text(), Number())).ToDictionary(StringComparer.Ordinal),
            All(() => KeyValuePair.Create(Text(), All(() => (Number(), Text())))).ToDictionary(StringComparer.Ordinal)) { Read = read, Flows = flows };
    }
}
