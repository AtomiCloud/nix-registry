// edits <first seed> <seeds> <edits for each>: makes solutions up, changes them at random, and compiles them for real. After every edit the look at only
// what it can change, with the old findings for the rest, must say the same as one look at everything. FAULT=<name> plants a known mistake, which must be found.
// JOBS=<seeds at once>, KEEP=<folder> writes down the code before and after each difference.
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text;
using DnCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

var (first, seeds, edits) = (int.Parse(args[0]), int.Parse(args[1]), int.Parse(args[2]));
int different = 0, moved = 0, narrow = 0, all = 0, tried = 0, untouched = 0;
var kinds = new ConcurrentDictionary<string, int>();
var rules = new ConcurrentDictionary<string, int>();
Parallel.For(first, first + seeds, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Environment.GetEnvironmentVariable("JOBS") ?? "4") }, seed =>
{
    var world = new World(seed);
    for (var step = 1; step <= edits; step++)
    {
        var before = world.Describe();
        var (what, result) = world.Edit();
        Interlocked.Increment(ref tried);
        kinds.AddOrUpdate(string.Join(' ', what.Split(' ').Where(w => !w.Any(char.IsDigit))), 1, (_, n) => n + 1);
        foreach (var rule in result.Rules) rules.AddOrUpdate(rule, 1, (_, n) => n + 1);
        Interlocked.Add(ref narrow, result.Reached);
        Interlocked.Add(ref all, result.Projects);
        if (result.Moved) Interlocked.Increment(ref moved);
        if (result.Untouched) Interlocked.Increment(ref untouched);
        if (result.Difference.Length == 0) continue;
        Interlocked.Increment(ref different);
        lock (rules) Console.WriteLine($"❌ seed {seed}, edit {step}: {what}\n{result.Difference}");
        if (Environment.GetEnvironmentVariable("KEEP") is not { } keep) return;
        Directory.CreateDirectory(keep);
        File.WriteAllText($"{keep}/{seed}-{step}-before.txt", before);
        File.WriteAllText($"{keep}/{seed}-{step}-after.txt", $"// {what}\n{result.Difference}\n{world.Describe()}");
        return;
    }
});
Console.WriteLine($"edits: {string.Join(", ", kinds.OrderByDescending(k => k.Value).Take(20).Select(k => $"{k.Key} {k.Value}"))}");
Console.WriteLine($"findings: {string.Join(", ", rules.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
Console.WriteLine($"{(different == 0 ? "✅" : "❌")} {tried} random edits: {different} different. {moved} changed some finding, {untouched} changed no facts at all, {(double)narrow / Math.Max(1, tried):F1} of {(double)all / Math.Max(1, tried):F1} projects looked at");
return different == 0 ? 0 : 1;

internal sealed record Result(string Difference, bool Moved, bool Untouched, int Reached, int Projects, IEnumerable<string> Rules);

internal sealed class World
{
    private static readonly string? Fault = Environment.GetEnvironmentVariable("FAULT");
    private static readonly List<MetadataReference> Framework = Frame();
    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Latest, DocumentationMode.Parse);
    private readonly Random random;
    private readonly Writer writer;
    private readonly List<Project> projects = [];
    private readonly List<List<DnCheck.Type>> shared = [];
    private readonly HashSet<int> gone = [];
    private readonly Dictionary<int, byte[]> images = [];
    private readonly Dictionary<int, string> built = [];
    private Dictionary<string, Sheet> facts = [];

    public World(int seed)
    {
        this.random = new Random(seed);
        this.writer = new Writer(this.random, this.Seen);
        for (var i = this.random.Next(4); i > 0; i--)
        {
            var types = new List<DnCheck.Type>();
            for (var t = 0; t < 1 + this.random.Next(2); t++) types.Add(this.writer.Type($"Shared{this.shared.Count}", types, t, shared: true));
            this.shared.Add(types);
        }
        var count = 3 + this.random.Next(6);
        for (var i = 0; i < count; i++)
        {
            var project = new Project($"P{i}", i, isTest: i > 1 && this.random.Next(4) == 0, isExe: i == count - 1) { Friends = this.random.Next(3) == 0 };
            for (var r = 0; r < i; r++) if (this.random.Next(3) == 0) project.Refs.Add(r);
            for (var l = 0; l < this.shared.Count; l++) if (this.random.Next(3) == 0) project.Links.Add(l);
            this.projects.Add(project);
            for (var t = 0; t < 1 + this.random.Next(5); t++) project.Types.Add(this.writer.Type(project.Name, this.Seen(project), t));
        }
        this.facts = this.Build(out _);
    }

    private static List<MetadataReference> Frame()
    {
        var packs = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, "packs", "Microsoft.NETCore.App.Ref");
        var folder = Directory.GetDirectories(Directory.GetDirectories(packs).Order(StringComparer.Ordinal).Last() + "/ref").Single();
        List<MetadataReference> framework = [.. new[] { "System.Runtime", "System.Console", "System.Collections", "System.Text.Json", "System.Xml.ReaderWriter", "System.Xml.XmlSerializer", "System.Linq", "System.Memory" }.Select(n => MetadataReference.CreateFromFile($"{folder}/{n}.dll"))];
        // Stands in for what no test can download. dncheck knows some of it by name.
        const string Code = """
            using System; using System.Reflection;
            namespace Library;
            public interface IEntityTypeConfiguration<T>; public interface IValidator<T>; public class Plugin;
            public class FactAttribute : Attribute;
            public static class Scans { public static void ApplyConfigurationsFromAssembly(Assembly a) { } public static void AddValidatorsFromAssembly(Assembly a) { } public static void AddPlugins(Assembly a) { } }
            public static class EndpointRouteBuilderExtensions { public static void MapPost(Delegate handler) { } }
            """;
        var library = CSharpCompilation.Create("Library", [CSharpSyntaxTree.ParseText(Code, Parse)], framework, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        framework.Add(MetadataReference.CreateFromImage(Emit(library), filePath: "/packages/library/Library.dll"));
        return framework;
    }

    private static byte[] Emit(CSharpCompilation compilation)
    {
        using var to = new MemoryStream();
        var emitted = compilation.Emit(to, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false));
        return emitted.Success ? to.ToArray() : throw new InvalidOperationException(string.Join('\n', emitted.Diagnostics));
    }

    // As in a build, a project also sees what its references refer to.
    private SortedSet<int> Reaches(int project)
    {
        var all = new SortedSet<int>();
        var left = new Stack<int>(this.projects[project].Refs);
        while (left.TryPop(out var one)) if (!this.gone.Contains(one) && all.Add(one)) foreach (var next in this.projects[one].Refs) left.Push(next);
        return all;
    }

    private List<DnCheck.Type> Seen(Project project) =>
        [.. project.Types, .. project.Types, .. this.Reaches(project.Number).SelectMany(r => this.projects[r].Types.Where(t => t.Public || this.projects[r].Friends)), .. project.Links.SelectMany(l => this.shared[l])];

    private List<Source> Sources(Project project)
    {
        List<Source> sources = [.. Source.Of($"/r/{project.Name}", $"namespace {project.Name};", project.Types), .. project.Links.Order().SelectMany(l => Source.Of($"/r/shared{l}", $"namespace Shared{l};", this.shared[l]))];
        var own = "global using System;\n" + (project.Friends ? string.Concat(this.projects.Select(p => $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{p.Name}\")]\n")) : "");
        sources.Add(new Source($"/r/{project.Name}/obj/Own.g.cs", own, []));
        if (project.IsExe) sources.Add(new Source($"/r/{project.Name}/Program.cs", $"namespace {project.Name}; public static class Program {{ public static int Main() => 1; }}", []));
        return sources;
    }

    public string Describe() => string.Join('\n', this.projects.Where(p => !this.gone.Contains(p.Number)).Select(p => $"#### {p.Name}{(p.IsTest ? " (test)" : "")} refers to {string.Join(' ', this.Reaches(p.Number))}\n" + string.Join('\n', this.Sources(p).Select(s => $"-- {s.Path}\n{s.Text}"))));

    /// <summary>Compiles what an edit made out of date, in order, and takes out what does not compile. The facts of the others stay.</summary>
    private Dictionary<string, Sheet> Build(out HashSet<string> compiled)
    {
        compiled = [];
        var now = this.facts.ToDictionary();
        foreach (var project in this.projects.Where(p => this.gone.Contains(p.Number))) now.Remove(project.Path);
        for (var i = 0; i < this.projects.Count; i++)
        {
            if (this.gone.Contains(i)) continue;
            var project = this.projects[i];
            var given = this.Given(project);
            if (this.built.GetValueOrDefault(i) == given) continue;
            var linked = project.Links.ToDictionary(l => l, l => string.Concat(Source.Of("", "", this.shared[l]).Select(s => s.Text)));
            var compilation = this.Compile(project);
            this.images[i] = Emit(compilation);
            this.built[i] = this.Given(project);
            now[project.Path] = this.Facts(project, compilation);
            compiled.Add(project.Path);
            // A shared file was mended, so whoever has it starts again.
            if (linked.Any(l => string.Concat(Source.Of("", "", this.shared[l.Key]).Select(s => s.Text)) != l.Value)) i = -1;
        }
        return now;
    }

    // All that the compiler gets: when it is the same, MSBuild compiles nothing.
    private string Given(Project project) => string.Join('\n', this.Sources(project).Select(s => s.Path + s.Text)) + string.Concat(this.Reaches(project.Number).Select(r => $"{r}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(this.images[r]))}"));

    private CSharpCompilation Compile(Project project)
    {
        var references = Framework.Concat(this.Reaches(project.Number).Select(r => MetadataReference.CreateFromImage(this.images[r], filePath: $"/r/P{r}/obj/ref/P{r}.dll"))).ToList();
        while (true)
        {
            var sources = this.Sources(project).ToDictionary(s => s.Path);
            var compilation = CSharpCompilation.Create(project.Name, sources.Values.Select(s => CSharpSyntaxTree.ParseText(s.Text, Parse, s.Path, Encoding.UTF8)), references,
                new CSharpCompilationOptions(project.IsExe ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, deterministic: true, concurrentBuild: false));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count == 0) return compilation;
            var types = project.Types.Concat(project.Links.SelectMany(l => this.shared[l])).ToList();
            var fixes = 0;
            foreach (var (type, line) in errors.Where(e => e.Location.IsInSource).Select(e => sources[e.Location.SourceTree!.FilePath].Origins.ElementAtOrDefault(e.Location.GetLineSpan().StartLinePosition.Line)).Distinct())
            {
                if (type is null) continue;
                fixes++;
                if (line is not null) type.Lines.Remove(line);
                else if (type.Bases.Count + type.Libraries.Count > 0) (type.Bases, _) = ([], type.Libraries.RemoveAll(_ => true));
                else if (!project.Types.Remove(type)) foreach (var l in project.Links) this.shared[l].Remove(type);
            }
            if (fixes == 0) throw new InvalidOperationException($"cannot be mended: {errors[0]}\n{this.Describe()}");
        }
    }

    // What Facts.Make does, for code that lies nowhere.
    private Sheet Facts(Project project, CSharpCompilation compilation)
    {
        static bool IsGenerated(string path) => path.Contains("/obj/", StringComparison.Ordinal);
        var owners = new Dictionary<IAssemblySymbol, string>(SymbolEqualityComparer.Default) { [compilation.Assembly] = project.Path };
        foreach (var reference in compilation.References.OfType<PortableExecutableReference>().Where(r => r.FilePath!.StartsWith("/r/", StringComparison.Ordinal)))
            owners[(IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!] = this.projects.Single(p => p.Name == Path.GetFileNameWithoutExtension(reference.FilePath)).Path;
        var names = new Names(project.Path, owners);
        var declarations = new Declarations(compilation, names, IsGenerated);
        var usage = new Usage(compilation, names, declarations);
        var (uses, inner) = usage.Collect();
        var comments = compilation.SyntaxTrees.Where(t => !IsGenerated(t.FilePath)).Select(t => (t.FilePath, Words: DeadCode.Comments(t.GetText().Lines.Select(l => l.ToString())))).Where(c => c.Words.Count > 0);
        // Through the bytes, as in a file.
        return Sheet.Load(new MemoryStream(new Sheet([], declarations.Types(), inner, uses, comments.ToDictionary(c => c.FilePath, c => c.Words, StringComparer.Ordinal)).Bytes()));
    }

    public (string What, Result Result) Edit()
    {
        var what = "";
        for (var left = this.random.Next(4) == 0 ? 2 : 1; left > 0; left--)
        {
            if (what.Length > 0) what += "; ";
            var number = this.random.Next(this.projects.Count);
            if (this.random.Next(25) == 0 && number < this.projects.Count - 1)
            {
                if (!this.gone.Remove(number)) this.gone.Add(number);
                this.built.Remove(number);
                what += $"P{number} is {(this.gone.Contains(number) ? "gone" : "there again")}";
            }
            else if (this.random.Next(12) == 0 && this.shared.Count > 0)
            {
                var file = this.random.Next(this.shared.Count);
                if (this.shared[file].Count == 0) this.shared[file].Add(this.writer.Type($"Shared{file}", [], 0, shared: true));
                else this.writer.Member(this.shared[file][0], this.shared[file]);
                what += $"more in the shared file {file}";
            }
            else what += $"P{number}: {this.writer.Edit(this.projects[number], this.projects.Count, this.shared.Count)}";
        }
        var old = this.facts;
        var now = this.Build(out var compiled);
        this.facts = now;

        var edited = compiled.Concat(old.Keys.Where(k => !now.ContainsKey(k))).ToDictionary(p => p, p => (Old: old.GetValueOrDefault(p), New: now.GetValueOrDefault(p)));
        if (Fault == "users") edited = edited.Where(e => what.Contains(Path.GetFileNameWithoutExtension(e.Key) + ":", StringComparison.Ordinal)).ToDictionary();
        var inflows = Outside.Inflows(old);
        foreach (var (project, parts) in inflows)
        {
            foreach (var from in parts.Keys.ToList())
            {
                var part = parts[from];
                parts[from] = Fault switch
                {
                    "types" => part with { Types = [] },
                    // An interface member that a class gets from its parent, in yet another project.
                    "inherited" => part with { Types = [.. part.Types.Where(t => new[] { t.Base }.Concat(t.Members.Select(m => m.Overrides)).Concat(t.Contracts.Select(c => c.Contract)).OfType<string>().Any(p => Outside.OwnerOf(p) == project))] },
                    "heirs" => part with { Uses = part.Uses.Where(u => Outside.OwnerOf(u.Key) == project).ToDictionary() },
                    "parameters" => part with { Uses = part.Uses.Where(u => !u.Key.Contains("#p", StringComparison.Ordinal) || Outside.OwnerOf(u.Key) == project).ToDictionary() },
                    "scans" => part with { Uses = part.Uses.Where(u => !u.Key.StartsWith("scan:", StringComparison.Ordinal)).ToDictionary() },
                    _ => part,
                };
            }
        }
        var having = old.SelectMany(o => Outside.Files(o.Value).Select(f => (File: f, Project: o.Key))).ToLookup(o => o.File, o => o.Project, StringComparer.Ordinal);
        var difference = new StringBuilder();
        var reached = 0;
        var isMoved = false;
        var rules = new HashSet<string>();
        foreach (var pass in new[] { "all", "production" })
        {
            bool Counts(string project) => pass == "all" || !this.projects.Single(p => p.Path == project).IsTest;
            var (looked, findings) = Outside.Look(pass, edited, p => old.GetValueOrDefault(p), p => inflows.GetValueOrDefault(p) ?? [], f => Fault == "shared" ? [] : having[f], Counts);
            reached = Math.Max(reached, looked.Count);
            var before = Said(pass, old, Counts);
            var wanted = Said(pass, now, Counts);
            // What the narrow look says nothing about stays as it was.
            var files = looked.SelectMany(p => new[] { old.GetValueOrDefault(p), now.GetValueOrDefault(p) }).OfType<Sheet>().SelectMany(Outside.Files).ToHashSet(StringComparer.Ordinal);
            var got = before.Where(f => !files.Contains(f.File)).Concat(findings).ToHashSet();
            if (Fault == "nothing") got = before;
            foreach (var finding in wanted.Except(got).Take(4)) difference.AppendLine($"   {pass}: missed {finding}");
            foreach (var finding in got.Except(wanted).Take(4)) difference.AppendLine($"   {pass}: too many {finding}");
            if (difference.Length > 0) difference.AppendLine($"   compiled {string.Join(' ', compiled.Select(Path.GetFileNameWithoutExtension))}; looked at {string.Join(' ', looked.Select(Path.GetFileNameWithoutExtension))}");
            isMoved |= !before.SetEquals(wanted);
            rules.UnionWith(wanted.Select(f => f.Rule.Split('.')[0]));
        }
        return (what, new Result(difference.ToString(), isMoved, edited.Values.All(e => e.Old is { } o && e.New is { } n && o.Bytes().AsSpan().SequenceEqual(n.Bytes())), reached, now.Count, rules));

        static HashSet<Finding> Said(string pass, Dictionary<string, Sheet> facts, Func<string, bool> counts) => [.. DeadCode.Report(pass, [.. facts.Where(f => counts(f.Key)).Select(f => f.Value)])];
    }
}
