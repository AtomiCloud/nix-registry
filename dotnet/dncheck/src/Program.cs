using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace DnCheck;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.WriteLine($"dncheck {typeof(Program).Assembly.GetName().Version?.ToString(3)}");
            return 0;
        }
        var options = Options.Parse(args);
        if (options is null) return 2;

        // Taken before any work, so an edit made while this runs is seen by the next run.
        var files = Memory.Snapshot(options.Root);
        var memory = options.Json is null ? Memory.Load(options) : null;
        var edited = memory?.EditedSources(files);
        if (memory is not null && edited is { Count: 0 })
        {
            Console.Write(memory.Output);
            return memory.ExitCode;
        }

        var records = ProjectRecord.Find(options.Root, options.Configuration);
        if (options.Build)
        {
            if (records.Count > 0) UseCompilerOf(records[0]);
            var quick = edited is not null && records.Count > 0 && Freshness.Unbuilt(options.Root, records).Count == 0;
            var failed = quick ? Patch(options, records, edited!) : Build.Run(options);
            if (failed != 0)
            {
                Console.Error.WriteLine("❌ The build failed, so nothing was checked.");
                return 3;
            }
            if (!quick) records = ProjectRecord.Find(options.Root, options.Configuration);
        }
        if (records.Count == 0)
        {
            Console.Error.WriteLine($"❌ No {options.Configuration} build records under {options.Root}. Run without --no-build.");
            return 2;
        }

        var problems = Freshness.Problems(options.Root, records);
        if (problems.Count > 0)
        {
            foreach (var problem in problems.Take(20)) Console.Error.WriteLine($"❌ {problem}");
            Console.Error.WriteLine($"❌ {problems.Count} reason(s) not to trust the last {options.Configuration} build. Build the solution again.");
            return 2;
        }

        UseCompilerOf(records[0]);
        var (code, output) = Run(options, records);
        Console.Write(output);
        if (options.Json is null) new Memory(Memory.KeyOf(options), files, code, output).Save(options);
        return code;
    }

    // The exact compiler that built the code: same language version, already precompiled.
    private static void UseCompilerOf(ProjectRecord record)
    {
        if (compiler is not null) return;
        compiler = Path.Combine(record.RoslynDir, "bincore");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = Path.Combine(compiler, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
    }

    private static string? compiler;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Patch(Options options, List<ProjectRecord> records, List<string> edited) => Recompile.Run(options, records, edited);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (int Code, string Output) Run(Options options, List<ProjectRecord> records) => Runner.Run(options, records);
}

public sealed record Options(string Root, string? Solution, string Configuration, bool Build, bool Lint, bool DeadCode, bool Timing, string? Json, List<string> Production)
{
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
                case "--json" when i + 1 < args.Length: json = args[++i]; break;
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

public sealed record ProjectRecord(string Path, string RoslynDir, bool IsTest, string RecordDir, string[] Arguments)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(this.Path);

    public static List<ProjectRecord> Find(string root, string configuration)
    {
        var found = new List<ProjectRecord>();
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var directory))
        {
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = System.IO.Path.GetFileName(child);
                if (name is "bin" or "node_modules" || (name.StartsWith('.') && name != ".")) continue;
                if (name == "obj")
                {
                    foreach (var file in Directory.EnumerateFiles(child, "dncheck.args", SearchOption.AllDirectories))
                    {
                        if (Read(file, configuration) is { } record) found.Add(record);
                    }
                    continue;
                }
                pending.Push(child);
            }
        }
        return [.. found.OrderBy(r => r.Path, StringComparer.Ordinal)];
    }

    private static ProjectRecord? Read(string file, string configuration)
    {
        var lines = File.ReadAllLines(file);
        string Header(string key) => lines.FirstOrDefault(l => l.StartsWith($"# {key}=", StringComparison.Ordinal))?[(key.Length + 3)..] ?? "";
        var project = Header("project");
        if (Header("config") != configuration || !File.Exists(project)) return null;
        return new ProjectRecord(
            project,
            Header("roslyn"),
            Header("test").Equals("true", StringComparison.OrdinalIgnoreCase),
            System.IO.Path.GetDirectoryName(file)!,
            [.. lines.Where(l => l.Length > 0 && !l.StartsWith("# ", StringComparison.Ordinal))]);
    }
}
