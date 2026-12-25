using System.Text;

namespace DnCheck;

/// <summary>One line of code: a member, or one value of an enum.</summary>
internal sealed record Line(string Kind, string Name, bool Static, string Text, int Part);

internal enum Shape { Class, Abstract, Static, Interface, Record, Struct, Enum }

/// <summary>A type of the made-up solution. A partial one is spread over several files.</summary>
internal sealed class Type(string space, string name, Shape shape, bool generic, bool isPublic, int parts, int file)
{
    public string Space => space;
    public string Name => name;
    public Shape Shape => shape;
    public bool Generic => generic;
    public bool Public => isPublic;
    public int Parts => parts;
    public int File => file;
    public List<Type> Bases { get; set; } = [];
    public List<string> Libraries { get; init; } = [];
    public List<Line> Lines { get; init; } = [];
    public string Ref => $"{space}.{name}{(generic ? "<int>" : "")}";

    public string Head(int part)
    {
        var words = (isPublic ? "public " : "internal ") + shape switch { Shape.Abstract => "abstract ", Shape.Static => "static ", _ => "" } + (parts > 1 ? "partial " : "")
            + shape switch { Shape.Interface => "interface ", Shape.Record => "record ", Shape.Struct => "struct ", Shape.Enum => "enum ", _ => "class " } + name + (generic ? "<T>" : "") + (shape == Shape.Record && part == 0 ? "(int A, string B)" : "");
        // Each part may say another half of it.
        var bases = this.Bases.Where((_, i) => i % parts == part || i == 0 && part == 0).Select(b => b.Ref + (b.Shape == Shape.Record ? "(A, B)" : "")).Concat(part == 0 ? this.Libraries : []).ToList();
        return words + (bases.Count > 0 ? " : " + string.Join(", ", bases) : "") + " {";
    }
}

/// <param name="Links">Files that it shares with other projects.</param>
internal sealed class Project(string name, int number, bool isTest, bool isExe)
{
    public string Name => name;
    public int Number => number;
    public bool IsTest => isTest;
    public bool IsExe => isExe;
    public string Path => $"/r/{name}/{name}.csproj";
    public HashSet<int> Refs { get; init; } = [];
    public HashSet<int> Links { get; init; } = [];
    public bool Friends { get; set; }
    public List<Type> Types { get; init; } = [];
}

/// <summary>Text of a file, and what each of its lines came from.</summary>
internal sealed record Source(string Path, string Text, List<(Type? Type, Line? Line)> Origins)
{
    public static IEnumerable<Source> Of(string folder, string head, List<Type> types)
    {
        foreach (var file in types.SelectMany(t => Enumerable.Range(0, t.Parts).Select(p => (File: (t.File + p) % 3, Type: t, Part: p))).GroupBy(t => t.File).OrderBy(g => g.Key))
        {
            var text = new StringBuilder(head).Append('\n');
            var origins = new List<(Type?, Line?)> { (null, null) };
            void Add(string line, Type type, Line? from)
            {
                text.Append(line).Append('\n');
                origins.Add((type, from));
            }
            foreach (var (_, type, part) in file)
            {
                Add(type.Head(part), type, null);
                foreach (var line in type.Lines.Where(l => l.Part % type.Parts == part)) Add("    " + line.Text, type, line);
                Add("}", type, null);
            }
            yield return new Source($"{folder}/F{file.Key}.cs", text.ToString(), origins);
        }
    }
}

/// <summary>Makes code up. It need not compile: whatever does not is taken out again.</summary>
internal sealed class Writer(Random random, Func<Project, List<Type>> seen)
{
    private int counter;

    private T Pick<T>(IReadOnlyList<T> from) => from[random.Next(from.Count)];

    private bool Is(int oneIn) => random.Next(oneIn) == 0;

    public Type Type(string space, List<Type> visible, int number, bool shared = false)
    {
        var shape = this.Pick([Shape.Class, Shape.Class, Shape.Class, Shape.Abstract, Shape.Static, Shape.Interface, Shape.Interface, Shape.Record, Shape.Struct, Shape.Enum]);
        var type = new Type(space, $"T{number}", shape, shape is not (Shape.Static or Shape.Enum or Shape.Record) && this.Is(6), !shared && !this.Is(6), shape is Shape.Enum ? 1 : this.Pick([1, 1, 2, 3]), random.Next(3));
        this.Inherit(type, visible);
        for (var left = 1 + random.Next(6); left > 0; left--) this.Member(type, visible);
        return type;
    }

    public void Inherit(Type type, List<Type> visible)
    {
        type.Bases = [];
        type.Libraries.Clear();
        if (type.Shape is Shape.Static or Shape.Enum) return;
        var parents = visible.Where(v => v != type && type.Shape switch { Shape.Record => v.Shape == Shape.Record, Shape.Class or Shape.Abstract => v.Shape is Shape.Class or Shape.Abstract, _ => false }).ToList();
        if (parents.Count > 0 && !this.Is(4)) type.Bases.Add(this.Pick(parents.Where(p => p.Space != type.Space).ToList() is { Count: > 0 } others && !this.Is(3) ? others : parents));
        var contracts = visible.Where(v => v != type && v.Shape == Shape.Interface).ToList();
        for (var i = 0; i < 2 && contracts.Count > 0; i++) if (this.Is(2) && this.Pick(contracts) is var one && !type.Bases.Contains(one)) type.Bases.Add(one);
        if (type.Shape == Shape.Class && this.Is(5)) type.Libraries.Add(this.Pick(["Library.IEntityTypeConfiguration<int>", "Library.IValidator<int>", "Library.Plugin"]));
        // What the parents ask for, mostly: here, or by its full name, or not at all because a parent has it.
        if (type.Shape == Shape.Interface) return;
        foreach (var (from, line) in type.Bases.SelectMany(All).Distinct().Where(b => b.Type.Shape == Shape.Interface || b.Line.Text.Contains(" abstract ") || (b.Line.Text.Contains(" virtual ") && this.Is(2))).ToList()) this.Implement(type, from, line, visible);
    }

    // With what it inherits. The code need not be right yet, so two types can inherit from each other.
    private static IEnumerable<(Type Type, Line Line)> All(Type type)
    {
        var seen = new HashSet<Type>();
        var left = new Stack<Type>([type]);
        while (left.TryPop(out var one))
        {
            if (!seen.Add(one)) continue;
            foreach (var line in one.Lines) yield return (one, line);
            foreach (var parent in one.Bases) left.Push(parent);
        }
    }

    private void Implement(Type type, Type from, Line line, List<Type> visible)
    {
        if (this.Is(12) || type.Lines.Any(l => l.Name == line.Name && l.Kind == line.Kind)) return;
        var isContract = from.Shape == Shape.Interface;
        // Its parent has one already, and knows nothing of this contract.
        if (isContract && !this.Is(4) && type.Bases.Where(b => b.Shape != Shape.Interface).SelectMany(All).Any(l => l.Line.Name == line.Name && l.Line.Kind == line.Kind && l.Line.Text.StartsWith("public ", StringComparison.Ordinal))) return;
        var words = isContract ? this.Pick(["public ", "public ", "public virtual ", ""]) : "public override ";
        if (words == "public virtual " && type.Shape == Shape.Struct) words = "public ";
        var name = words.Length == 0 ? $"{from.Ref}.{line.Name}" : line.Name;
        var body = this.Pick(["a", "1"]);
        var kind = words.Length == 0 ? "explicit" : line.Kind;
        var text = line.Kind switch
        {
            "method" => $"{words}int {name}(int a) {this.Body(type, visible, "a", "a")}",
            "property" => $"{words}int {name} {(this.Is(2) ? "{ get; set; }" : "{ get => 1; set { } }")}",
            "indexer" => $"{words}int {name}[int a] {{ get => {body}; set {{ }} }}",
            "event" => $"{words}event Action? {name}{(words.Length == 0 ? " { add { } remove { } }" : ";")}",
            _ => null,
        };
        if (text is not null) type.Lines.Add(new Line(kind, line.Name, false, text, random.Next(3)));
    }

    public void Member(Type type, List<Type> visible)
    {
        var number = random.Next(5);
        var part = random.Next(3);
        var isStatic = type.Shape == Shape.Static || (type.Shape != Shape.Interface && this.Is(4));
        void Add(string kind, string name, string text, bool? at = null)
        {
            if (this.Is(25)) text += " // ReSharper disable once " + this.Pick(["All", "UnusedMember.Global", "UnusedType.Global", "UnusedParameter.Global"]);
            type.Lines.Insert(random.Next(type.Lines.Count + 1), new Line(kind, name, at ?? isStatic, text, part));
        }
        if (type.Shape == Shape.Enum)
        {
            if (!type.Lines.Exists(l => l.Name == $"V{number}")) Add("value", $"V{number}", $"V{number},", true);
            return;
        }
        if (type.Shape == Shape.Interface)
        {
            switch (random.Next(7))
            {
                case 3 when !type.Lines.Exists(l => l.Kind == "indexer"): Add("indexer", "this", "int this[int a] { get; set; }"); break;
                case 0: Add("property", $"P{number}", $"int P{number} {{ get; set; }}"); break;
                case 1: Add("event", $"E{number}", $"event Action? E{number};"); break;
                case 2: Add("method", $"M{number}", $"int M{number}(int a) => a;"); break;
                default: Add("method", $"M{number}", $"int M{number}(int a);"); break;
            }
            return;
        }
        var access = this.Pick(["public ", "public ", "public ", "public ", "internal ", "private "]) + (isStatic ? "static " : "");
        var more = !isStatic && access == "public " && type.Shape is Shape.Class or Shape.Abstract ? this.Pick(["", "", "virtual ", "new ", type.Shape == Shape.Abstract ? "abstract " : "virtual "]) : "";
        if (isStatic) more = "";
        switch (random.Next(17))
        {
            case 16 when !isStatic && !type.Lines.Exists(l => l.Kind == "indexer"): Add("indexer", "this", more == "abstract " ? $"{access}{more}int this[int a] {{ get; set; }}" : $"{access}{more}int this[int a] {this.Pick(["=> a;", "=> 1;", "{ get => 1; set { } }", "{ get => a; private set { } }"])}"); break;
            case 0 or 1 or 2 or 3 or 4: Add("method", $"M{number}", more == "abstract " ? $"{access}{more}int M{number}(int a);" : $"{access}{more}int M{number}(int a) {this.Body(type, visible, "a", "a")}"); break;
            case 5: Add("do", $"D{number}", $"{access}{(more == "abstract " ? "" : more)}void D{number}({this.Any(visible)?.Ref ?? "int"} b, int c = 0) {{ {this.Statement(type, visible)} {this.Statement(type, visible)} }}"); break;
            case 6 or 7: Add("property", $"P{number}", more == "abstract " ? $"{access}{more}int P{number} {{ get; set; }}" : $"{access}{more}int P{number} {this.Pick(["{ get; set; }", "{ get; set; } = 1;", "{ get; private set; }", "=> 1;", "{ get => 1; set { } }", "{ get => 1; private set { } }"])}"); break;
            case 8: Add("field", $"F{number}", access + this.Pick([$"int F{number};", $"int F{number} = 1;", $"readonly int F{number} = 2;", $"{this.Any(visible)?.Ref ?? "int"} F{number} = default!;"])); break;
            case 9: Add("event", $"E{number}", $"{access}event Action? E{number};"); break;
            case 10 when type.Shape is Shape.Class or Shape.Abstract: Add("constructor", "", $"{(this.Is(4) ? "protected" : "public")} {type.Name}({this.Pick(["", "int a", "int a, int b", "string a"])}) {{ {this.Statement(type, visible)} }}", false); break;
            case 11 when type.Shape != Shape.Struct || true: Add("nested", $"N{number}", $"{access.Replace("static ", "")}{this.Pick(["class", "sealed class", "record", "struct"])} N{number} {{ public int M0(int a) => {this.Pick(["a", "1"])}; public int P0 {{ get; set; }} }}", true); break;
            case 12: Add("generic", $"G{number}", $"{access}U G{number}<U, W>(U a) => a;"); break;
            case 13 when type.Shape == Shape.Static && !type.Generic && this.Any(visible) is { } on: Add("extension", $"X{number}", $"public static int X{number}(this {on.Ref} a) => {this.Pick(["1", "a.GetHashCode()"])};", true); break;
            case 14 when type.Shape != Shape.Static: Add("test", $"Z{number}", $"{(this.Is(2) ? "[Library.Fact] " : "")}public void Z{number}() {{ {this.Statement(type, visible)} }}", false); break;
            case 15 when type.Parts > 1 && type.Shape != Shape.Record:
                Add("partial", $"H{number}", $"partial void H{number}(int a);", false);
                if (!this.Is(3)) type.Lines.Add(new Line("partial", $"H{number}", false, $"partial void H{number}(int a) {{ {this.Statement(type, visible)} }}", part + 1));
                break;
            default: Add("method", $"M{number}", $"{access}int M{number}(int a) {this.Body(type, visible, "a", "1")}"); break;
        }
    }

    private Type? Any(List<Type> visible) => visible.Where(v => v.Shape != Shape.Static).ToList() is { Count: > 0 } some ? this.Pick(some) : null;

    private string Body(Type type, List<Type> visible, string read, string other) => random.Next(5) switch
    {
        0 => $"=> {read};",
        1 => $"=> {other};",
        2 => $"{{ return {this.Value(type, visible)}; }}",
        _ => $"{{ {this.Statement(type, visible)} {(this.Is(2) ? this.Statement(type, visible) + " " : "")}return {(this.Is(2) ? read : "1")}; }}",
    };

    private string Value(Type type, List<Type> visible) => this.Target(type, visible) is var (on, line, at) && line is { Kind: "method" } ? $"{on}.{line.Name}({at})" : line is { Kind: "property" } ? $"{on}.{line.Name}" : "1";

    // Some member of some type, and how to reach it from here.
    private (string On, Line? Line, string At) Target(Type type, List<Type> visible)
    {
        if (visible.Count == 0) return ("this", null, "");
        var others = visible.Where(v => v.Space != type.Space).ToList();
        var of = this.Is(4) ? type : others.Count > 0 && !this.Is(3) ? this.Pick(others) : this.Pick(visible);
        var members = this.Is(3) ? All(of).Select(a => a.Line).ToList() : of.Lines;
        var line = members.Count == 0 ? null : this.Pick(members);
        var on = line is { Static: true } ? of.Ref
            : of == type && !this.Is(3) ? this.Pick(["this", "this", "base"])
            : of.Shape switch { Shape.Record => $"new {of.Ref}(1, \"b\")", Shape.Class or Shape.Struct when !this.Is(3) => $"new {of.Ref}({this.Pick(["", "", "1"])})", _ => $"(({of.Ref})null!)" };
        return (on, line, this.Pick(["1", "2"]));
    }

    public string Statement(Type type, List<Type> visible)
    {
        var (on, line, at) = this.Target(type, visible);
        var some = this.Any(visible)?.Ref ?? "string";
        var name = $"v{this.counter++ % 50}";
        return random.Next(22) switch
        {
            20 => $"foreach (var {name} in new[] {{ 1 }}) {{ {this.Pick(["", $"_ = {name};"])} }}",
            21 => $"Func<int, int> {name} = delegate (int w) {{ return {this.Pick(["w", "1"])}; }};",
            0 => $"_ = new {some}();",
            1 => $"var {name} = typeof({some});",
            2 => $"object {name} = {on}; _ = {name} is {some};",
            3 => $"_ = nameof({some});",
            4 => $"_ = System.Text.Json.JsonSerializer.Serialize({on});",
            5 => $"_ = new System.Xml.Serialization.XmlSerializer(typeof({some}));",
            6 => $"Console.WriteLine($\"{{{on}}}\");",
            7 or 12 => $"Library.Scans.{this.Pick(["ApplyConfigurationsFromAssembly", "AddValidatorsFromAssembly", "AddPlugins"])}(typeof({some}).Assembly);",
            8 => $"Library.EndpointRouteBuilderExtensions.MapPost(({some} x) => x);",
            9 => $"int {name}(int q) => {this.Pick(["q", "1"])}; {(this.Is(2) ? $"_ = {name}(1);" : "")}",
            10 => $"Func<int, int> {name} = w => {this.Pick(["w", "1"])}; {(this.Is(2) ? $"_ = {name}(1);" : "")}",
            _ => line switch
            {
                null => $"{some}? {name} = default;",
                { Kind: "method" } => this.Pick([$"{on}.{line.Name}({at});", $"_ = {on}.{line.Name}({at});", $"Func<int, int> {name} = {on}.{line.Name}; {name}(1);"]),
                { Kind: "do" } => $"{on}.{line.Name}(default!);",
                { Kind: "test" } => $"{on}.{line.Name}();",
                { Kind: "property" or "field" } => this.Pick([$"_ = {on}.{line.Name};", $"var {name} = {on}; {name}.{line.Name} = default!;", $"{on}.{line.Name} = default!;", $"{on}.{line.Name} += 1;", $"_ = nameof({on}.{line.Name});"]),
                { Kind: "indexer" } => this.Pick([$"_ = {on}[1];", $"{on}[1] = 2;", $"{on}[1] += 2;"]),
                { Kind: "event" } => $"{on}.{line.Name} += () => {{ }};",
                { Kind: "generic" } => $"_ = {on}.{line.Name}<int, string>(1);",
                { Kind: "extension" } => $"_ = {on}.{line.Name}({this.Pick(["default!", "null!"])});",
                { Kind: "nested" } => this.Pick([$"_ = new {on}.{line.Name}();", $"_ = new {on}.{line.Name}().M0(1);", $"new {on}.{line.Name}().P0 = 1;"]),
                { Kind: "value" } => $"_ = {on}.{line.Name};",
                { Kind: "partial" } => $"{line.Name}(1);",
                _ => $"_ = {on};",
            },
        };
    }

    /// <summary>Changes one project: its code, what its types are, or what it refers to.</summary>
    public string Edit(Project project, int projects, int links)
    {
        var types = project.Types;
        var visible = seen(project);
        var type = types.Count > 0 ? this.Pick(types) : null;
        // Most edits are inside a method. Then nobody else is compiled again, and only what was written down says what they do.
        const string Head = "(int a) ";
        if (this.Is(2) && types.SelectMany(t => t.Lines.Where(l => l.Kind is "method" or "explicit" && l.Text.Contains(Head) && !l.Text.EndsWith(");", StringComparison.Ordinal)).Select(l => (Type: t, Line: l))).ToList() is { Count: > 0 } methods)
        {
            var (of, line) = this.Pick(methods);
            of.Lines[of.Lines.IndexOf(line)] = line with { Text = line.Text[..(line.Text.IndexOf(Head, StringComparison.Ordinal) + Head.Length)] + this.Body(of, visible, "a", "1") };
            return $"inside {of.Name}.{line.Name}";
        }
        switch (random.Next(14))
        {
            case 0: types.Insert(random.Next(types.Count + 1), this.Type(project.Name, visible, Enumerable.Range(0, 99).First(n => !types.Exists(t => t.Name == $"T{n}")))); return "a new type";
            case 1 when types.Count > 1: types.Remove(type!); return $"without {type!.Name}";
            case 2 when type is not null: this.Inherit(type, visible); return $"{type.Name} inherits from something else";
            case 3 when type is not null: types[types.IndexOf(type)] = this.Type(project.Name, visible, int.Parse(type.Name[1..])); return $"another {type.Name}";
            case 4 when types.Count > 1: types.Remove(type!); types.Insert(random.Next(types.Count + 1), type!); return $"{type!.Name} moved";
            case 5 when type is not null:
                var again = new Type(type.Space, type.Name, type.Shape, type.Generic, !type.Public, 1 + random.Next(3), random.Next(3)) { Bases = type.Bases, Libraries = type.Libraries, Lines = type.Lines };
                foreach (var other in types) other.Bases = [.. other.Bases.Select(b => b == type ? again : b)];
                types[types.IndexOf(type)] = again;
                return $"{type.Name} in other files, for others or not";
            case 6 when project.Number > 0: if (random.Next(project.Number) is var r && !project.Refs.Remove(r)) project.Refs.Add(r); return $"refers to P{r} or no more";
            case 7 when links > 0: if (random.Next(links) is var l && !project.Links.Remove(l)) project.Links.Add(l); return $"has the shared file {l} or no more";
            case 8 when this.Is(3): project.Friends = !project.Friends; return "shows its internals or no more";
            case 9 when type is { Lines.Count: > 0 }: type.Lines.RemoveAt(random.Next(type.Lines.Count)); return $"one member less in {type.Name}";
            default:
                if (type is null) goto case 0;
                for (var left = 1 + random.Next(3); left > 0; left--) this.Member(type, visible);
                return $"more in {type.Name}";
        }
    }
}
