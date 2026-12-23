using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

namespace DnCheck;

public static class Program
{
    private const int Clean = 0, Found = 1, Unchecked = 2, Broken = 3;

    public static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.WriteLine($"dncheck {typeof(Program).Assembly.GetName().Version?.ToString(3)}, made with SDK {Sdk.BuiltWith}");
            return Clean;
        }
        if (Options.Parse(args) is not { } options) return Unchecked;
        try
        {
            using var store = new Store(options);
            return Check(options, store);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"❌ Could not check: {(e is InvalidOperationException ? e.Message : e)}");
            return Unchecked;
        }
    }

    private static int Check(Options options, Store store)
    {
        var start = DateTime.UtcNow;
        var memory = store.Load();
        var before = Take(options, memory?.Scope ?? Scope.Unknown);
        var changes = memory is null ? null : Stamps.Changes(memory.Files, before);
        if (changes is { Count: 0 } && memory!.Answers.TryGetValue(options.Question, out var known)) return Print(options, memory.Scope, known);
        if (!options.Build && changes is not { Count: 0 })
        {
            foreach (var change in (changes ?? []).Take(20)) Console.Error.WriteLine($"❌ {Named(options, change)} changed after the last build");
            Console.Error.WriteLine($"❌ {(changes is null ? $"dncheck has not built {options.Root} in {options.Configuration}" : "The last build is out of date")}. Run without --no-build.");
            return Unchecked;
        }

        var run = memory?.Run;
        var scope = memory?.Scope;
        var projects = memory is null ? [] : Project.Load(memory.Run);
        if (projects.Count == 0 || changes is not { Count: 0 })
        {
            // A new SDK or a shared setting speaks for no old record, and the old compiler may be gone.
            var trusted = projects.Count > 0 && !changes!.Any(scope!.IsShared);
            if (trusted) UseCompilerOf(projects[0]);
            if (trusted && IsEnough(projects, scope!, changes!))
            {
                if (Patch(projects, changes!) != 0) return Failed();
            }
            else
            {
                Sdk.Check(options.Root);
                run = store.NewRun();
                var code = Rebuild(options, store.Output, run, trusted ? Unchanged(projects, changes!) : [], changes is not null && changes.Any(c => IsInvisible(c, before, memory!)), out projects);
                if (code != Clean) return code;
                scope = Scope.Of(projects, Build.Imports(run));
            }
        }
        UseCompilerOf(projects[0]);

        var findings = Run(options, projects, scope!);
        var torn = false;
        if (options.Build)
        {
            var after = Take(options, scope!);
            foreach (var moved in Moved(before, after, scope!, start))
            {
                Console.Error.WriteLine($"⚠️ {Named(options, moved)} changed while this ran. Run again to check it.");
                if (before.TryGetValue(moved, out var old)) after[moved] = old;
                else after.Remove(moved);
                torn |= old is not null && scope!.Inputs.Contains(moved);
            }
            store.Save(new Memory(run!, DateTime.UtcNow, scope!, after, new(changes is { Count: 0 } ? memory!.Answers : []) { [options.Question] = findings }));
        }
        // Part of this answer is about code that is no longer there, so it is never good news.
        if (torn && findings.Count == 0) throw new InvalidOperationException("the code changed while this ran");
        return Print(options, scope, findings);
    }

    // The answer itself is no input.
    private static Dictionary<string, string> Take(Options options, Scope scope)
    {
        var stamps = Stamps.Take(options.Root, scope);
        if (options.Json is not null) stamps.Remove(options.Json);
        return stamps;
    }

    private static int Rebuild(Options options, string output, string run, List<string> keep, bool fromScratch, out List<Project> projects)
    {
        projects = [];
        // A second round only when MSBuild skipped a project that it should compile with other files than last time.
        for (var round = 0; round < 2; round++)
        {
            if (Directory.Exists(run)) Directory.Delete(run, recursive: true);
            if (Build.Run(options, output, run, keep, fromScratch) != 0)
            {
                if (Build.StyleErrors(options, run) is not { } errors) return Failed();
                Console.Error.WriteLine("❌ A style rule set to error stopped the build, so there may be more, and dead code was not checked.");
                return Print(options, null, errors);
            }
            projects = Project.Load(run);
            if (projects.Count == 0) throw new InvalidOperationException("the build compiled no C# project");
            UseCompilerOf(projects[0]);
            keep = Current(projects);
            if (keep.Count == projects.Count) break;
        }
        var current = keep;
        if (projects.FirstOrDefault(p => !current.Contains(p.Id)) is { } stale) throw new InvalidOperationException($"the build left no usable record of {stale.Name}");

        var built = projects.Select(p => p.File).ToHashSet(Paths.Comparer);
        if ((options.Solution ?? OnlySolution(options.Root)) is { } solution && Project.Named(solution).FirstOrDefault(p => !built.Contains(p)) is { } missing)
            throw new InvalidOperationException($"{Named(options, missing)} is in the solution, but the {options.Configuration} build leaves it out");
        return Clean;
    }

    // What `dotnet build` picks by itself. It refuses to choose between two.
    private static string? OnlySolution(string root) =>
        Directory.EnumerateFiles(root).FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".sln" or ".slnx");

    // MSBuild goes by file times. A file that is gone, or that arrived with an old time, is news it cannot see.
    private static bool IsInvisible(string change, Dictionary<string, string> before, Memory memory) =>
        Path.IsPathRooted(change) && !change.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !memory.Scope.IsOwn(change)
        && (!before.ContainsKey(change) || !File.Exists(change) || File.GetLastWriteTimeUtc(change) < memory.Taken);

    private static List<string> Moved(Dictionary<string, string> before, Dictionary<string, string> after, Scope scope, DateTime start) =>
        [.. after.Where(a => before.TryGetValue(a.Key, out var old) ? old != a.Value : File.Exists(a.Key) && File.GetLastWriteTimeUtc(a.Key) >= start && !scope.IsImmutable(a.Key))
            .Select(a => a.Key).Concat(before.Keys.Where(b => !after.ContainsKey(b) && !File.Exists(b)))
            .Where(p => Path.IsPathRooted(p) && !scope.IsOwn(p))];

    private static string Named(Options options, string change) => Path.IsPathRooted(change) ? Paths.Shown(options.Root, change) : change;

    private static int Failed()
    {
        Console.Error.WriteLine("❌ The build failed, so nothing was checked.");
        return Broken;
    }

    private static int Print(Options options, Scope? scope, List<Finding> findings)
    {
        if (options.Json is not null) File.WriteAllText(options.Json, JsonSerializer.Serialize(findings));
        var output = new StringBuilder();
        foreach (var f in findings) output.AppendLine($"{f.File}:{f.Line}: [{f.Pass}] {f.Rule}: {f.Message}");
        var of = scope is null ? "" : $"{scope.Folders.Count} projects, SDK {Path.GetFileName(scope.Sdk)}: ";
        Console.Write(output.AppendLine(findings.Count == 0 ? $"✅ {of}no issues found" : $"❌ {of}{findings.Count} issue(s)"));
        return findings.Count == 0 ? Clean : Found;
    }

    // The exact compiler that built the code: same language version, already precompiled.
    private static void UseCompilerOf(Project project)
    {
        if (compiler is not null) return;
        compiler = Path.Combine(project.RoslynDir, "bincore");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = Path.Combine(compiler, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
    }

    private static string? compiler;

    // The compiler's types may only be touched after UseCompilerOf, so each step that needs them is a method of its own.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsEnough(List<Project> projects, Scope scope, List<string> changes) => Recompile.IsEnough(projects, scope, changes);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<string> Unchanged(List<Project> projects, List<string> changes) => [.. projects.Where(p => p.HasRecord && !p.Inputs.Any(changes.ToHashSet(Paths.Comparer).Contains)).Select(p => p.Id)];

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<string> Current(List<Project> projects) => [.. projects.Where(p => p.IsCurrent).Select(p => p.Id)];

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Patch(List<Project> projects, List<string> changes) => Recompile.Run(projects, changes);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<Finding> Run(Options options, List<Project> projects, Scope scope) => Runner.Run(options, projects, scope);
}

public sealed record Options(string Root, string? Solution, string Configuration, bool Build, bool Lint, bool DeadCode, bool Timing, string? Json, List<string> Production)
{
    /// <summary>The options that change the findings.</summary>
    public string Question => string.Join('|', this.Lint, this.DeadCode, string.Join(',', this.Production));

    public static Options? Parse(string[] args)
    {
        string root = Directory.GetCurrentDirectory(), configuration = "Release";
        bool build = true, lint = false, dead = false, timing = false;
        string? json = null, solution = null;
        var production = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--no-build": build = false; break;
                case "--lint": lint = true; break;
                case "--dead-code": dead = true; break;
                case "--timing": timing = true; break;
                case "-c" or "--configuration" when i + 1 < args.Length: configuration = args[++i]; break;
                case "--production" when i + 1 < args.Length: production.Add(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = Path.GetFullPath(args[++i]); break;
                case var path when !path.StartsWith('-') && Directory.Exists(path): root = Path.GetFullPath(path); break;
                case var file when !file.StartsWith('-') && File.Exists(file):
                    solution = Path.GetFullPath(file);
                    root = Path.GetDirectoryName(solution)!;
                    break;
                default:
                    Console.Error.WriteLine("usage: dncheck [folder or solution] [--no-build] [--lint] [--dead-code] [--production 'App*/*.csproj']... [-c Release] [--json file] [--timing]");
                    return null;
            }
        }
        if (!lint && !dead) lint = dead = true;
        // The compiler reports real paths, so a root behind a link (macOS's /tmp and /var) must be one too.
        root = RealPath(root);
        if (solution is not null) solution = Path.Combine(root, Path.GetFileName(solution));
        return new Options(root, solution, configuration, build, lint, dead, timing, json, production);
    }

    private static string RealPath(string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent) return path;
        var here = Path.Combine(RealPath(parent), Path.GetFileName(path));
        return new DirectoryInfo(here).ResolveLinkTarget(returnFinalTarget: true) is { } target ? RealPath(target.FullName) : here;
    }
}
