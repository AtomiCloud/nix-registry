using System.Diagnostics;
using System.IO.Enumeration;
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
        if (args.Any(a => a is "--help" or "-h"))
        {
            Console.WriteLine(Options.Usage);
            return Clean;
        }
        if (Options.Parse(args) is not { } options) return Unchecked;
        // An old answer must not pass for this one.
        if (options.Json is not null) File.Delete(options.Json);
        try
        {
            Paths.Use(options.Root);
            using (var store = new Store(options))
            {
                if (!options.Memory || Environment.GetEnvironmentVariable(Again) is not null) store.Clear();
                try
                {
                    return Check(options, store);
                }
                catch (Exception e) when (options.Build && options.Memory && store.WasUsed && Environment.GetEnvironmentVariable(Again) is null && All(e).All(i => i is not (Refused or UnauthorizedAccessException)))
                {
                    Console.Error.WriteLine($"⚠️ This does not fit what dncheck remembers, so it forgets that and starts again: {Say(e)}");
                }
            }
            return Afresh(args);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"❌ Could not check: {Say(e)}");
            return Unchecked;
        }
    }

    // Set in the process that starts with nothing remembered. If that one fails too, the memory was not to blame.
    private const string Again = "DNCHECK_AGAIN";

    // Work that ran side by side wraps what went wrong, and there can be more than one.
    private static IEnumerable<Exception> All(Exception e) => e is AggregateException many ? many.Flatten().InnerExceptions : [e];

    // Once is enough.
    private static readonly HashSet<string> Seen = [];

    private static string Say(Exception e) => string.Join('\n', All(e).Select(i => i is Refused or InvalidOperationException or IOException or UnauthorizedAccessException ? i.Message : i.ToString()).Distinct().Order(StringComparer.Ordinal));

    // A compiler stays loaded for as long as a process lives.
    private static int Afresh(string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var argument in args) start.ArgumentList.Add(argument);
        start.Environment[Again] = "1";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dncheck did not start again");
        process.WaitForExit();
        return process.ExitCode;
    }

    private static int Check(Options options, Store store)
    {
        // An answer about code that changed under it is no answer, so it is asked again.
        for (var left = 3; ; left--)
        {
            var (code, moved) = CheckOnce(options, store);
            foreach (var file in moved) Console.Error.WriteLine($"⚠️ {Named(options, file)} changed while this ran.{(left > 1 ? " Checking again." : "")}");
            if (moved.Count == 0) return code;
            if (left == 1) throw new Refused("the code keeps changing while this runs");
            // Not even what this run itself remembers.
            if (!options.Memory) store.Restart();
        }
    }

    private static (int Code, List<string> Moved) CheckOnce(Options options, Store store)
    {
        var watch = Stopwatch.StartNew();
        void Mark(string what)
        {
            if (options.Timing) Console.Error.WriteLine($"⏱ {what}: {watch.ElapsedMilliseconds} ms");
        }

        var start = DateTime.UtcNow;
        var memory = store.Load();
        var before = Take(options, memory?.Scope ?? Scope.Unknown);
        var changes = memory is null ? null : Stamps.Changes(memory.Files, before, memory.Scope);
        Mark("changes");
        if (changes is { Count: 0 } && memory!.Scope.Unclear.Count > 0 && options.Build) changes = memory.Scope.Unclear;
        if (changes is { Count: 0 } && memory!.Answers.TryGetValue(options.Question, out var known)) return (Print(options, memory.Scope, known, memory.Warnings), []);
        if (!options.Build && changes is not { Count: 0 })
        {
            foreach (var change in (changes ?? []).Take(20)) Console.Error.WriteLine($"❌ {Named(options, change)} changed after the last build");
            Console.Error.WriteLine($"❌ {(changes is null ? $"dncheck has not checked {options.Root} in {string.Join(" and ", options.Configurations)}" : "The last build is out of date")}. Run without --no-build.");
            return (Unchecked, []);
        }

        var projects = memory is null ? [] : Project.Load(memory.Run);
        var run = memory?.Run;
        var scope = memory?.Scope;
        // A new SDK speaks for no old record, and the old compiler may be gone. Which SDK it is, global.json can change.
        var trusted = projects.Count > 0 && !changes!.Any(c => c.StartsWith("sdk:", StringComparison.Ordinal) || Path.GetFileName(c).Equals("global.json", StringComparison.OrdinalIgnoreCase));
        if (trusted) UseCompilerOf(projects);
        var way = !trusted || !IsEnough(run!, projects, scope!, changes!, before) ? How.Quick : How.Alone;
        if (way == How.Quick && (changes is null || changes.Any(c => IsInvisible(c, before, memory!)))) store.Forget();
        for (; ; way++)
        {
            if (way != How.Alone)
            {
                Sdk.Check(options.Root);
                run = store.NewRun();
                Directory.CreateDirectory(run);
                if (trusted) KeepRecords(projects, scope!, changes!, run);
                if (!Record(options, store, run, way == How.Full, out projects))
                {
                    if (way == How.Quick) continue;
                    Console.Error.WriteLine("❌ The build failed, so nothing was checked.");
                    return (Broken, []);
                }
                scope = Scope.Of(projects, run, options.Root, store.Output);
                foreach (var search in scope.Unclear) Console.Error.WriteLine($"⚠️ {search}, and dncheck cannot tell where that is, so every run starts MSBuild.");
            }
            else if (NeedsRewrite(projects, changes!))
            {
                run = store.NewRun();
                Project.Rewrite(projects, run, changes!);
                projects = Project.Load(run);
            }
            UseCompilerOf(projects);
            Mark(way == How.Alone ? "arguments" : "msbuild");

            var state = way == How.Alone ? before : Take(options, scope!);
            foreach (var mystery in Stamps.Mysteries(state, scope!).Where(Seen.Add)) Console.Error.WriteLine($"⚠️ dncheck cannot tell what is in {Named(options, mystery)}, so every run starts MSBuild.");
            var (findings, warnings, used, problem, changed, opened) = Analyze(options, projects, scope!, state, store, way);
            // Files that only the code names. From now on they count as well.
            foreach (var (file, stamp) in opened)
            {
                scope!.Inputs.Add(file);
                state.TryAdd(file, stamp);
            }
            Mark("check");
            if (options.Timing) Console.Error.WriteLine($"⏱ compiler: {compiler}");
            // A build may need what an earlier step of it has built.
            if (problem is { IsSure: false } && (way == How.Quick || (way == How.Alone && problem.IsOld))) continue;

            var moved = Moved(before, Take(options, memory?.Scope ?? Scope.Unknown), scope!).Concat(Moved(state, Take(options, scope!), scope!)).Concat(changed)
                .Concat(Written(before, state, scope!, options.Root, start, Build.Restored(run!))).Concat(Lost(before, state, scope!, start, Build.Restored(run!))).ToHashSet(Paths.Comparer).ToList();
            if (problem is not null && moved.Count == 0)
            {
                if (problem is { IsSure: false } && way == How.Full) throw new InvalidOperationException($"the build passed, but not when dncheck compiles the same code:\n{problem.Text}");
                Console.Error.WriteLine(problem.Text);
                Console.Error.WriteLine("❌ The build failed, so nothing was checked.");
                return (Broken, []);
            }

            // What the compiler reads was read once and is known. For the rest, only MSBuild knows what it saw.
            foreach (var file in moved.Where(f => !IsDirect(projects, f) || before.GetValueOrDefault(f) != state.GetValueOrDefault(f))) state[file] = "moved";
            var answers = new Dictionary<string, List<Finding>>(changes is { Count: 0 } ? memory!.Answers : []);
            if (moved.Count == 0) answers[options.Question] = findings;
            if (problem is null) store.Save(new Memory(run!, DateTime.UtcNow, scope!, state, answers, warnings), used, projects.Count);
            Mark("save");
            return (moved.Count == 0 ? Print(options, scope, findings, warnings) : Unchecked, moved);
        }
    }

    private enum How
    {
        /// <summary>With the compiler arguments of the last build.</summary>
        Alone,

        /// <summary>MSBuild, up to where the compiler would start.</summary>
        Quick,

        /// <summary>All of the build.</summary>
        Full,
    }

    // The answer itself is no input.
    private static Dictionary<string, string> Take(Options options, Scope scope)
    {
        var stamps = Stamps.Take(options.Root, scope);
        if (options.Json is not null) stamps.Remove(options.Json);
        return stamps;
    }

    private static bool Record(Options options, Store store, string run, bool isFull, out List<Project> projects)
    {
        projects = [];
        // A second round only when MSBuild skipped a project that it should compile with other files than last time.
        for (var round = 0; ; round++)
        {
            foreach (var configuration in options.Configurations)
            {
                // Only a second build can tell what it would build differently.
                if (!isFull && configuration == "Debug" && Project.Load(run) is [{ Configuration: "Release" } first, ..] release
                    && Build.IsDebugKnown(run, options.Root, options.Solution ?? OnlySolution(options.Root), first.Sdk) && Project.AddDebug(release)) continue;
                if (!Build.Run(options, configuration, store, run, isFull)) return false;
            }
            projects = Project.Load(run);
            if (projects.FirstOrDefault(p => p.Language != "C#") is { } other)
                throw new Refused($"{Named(options, other.File)} is not C#. dncheck cannot see what it uses, so it does not check a solution that has one.");
            if (projects.Count == 0) throw new InvalidOperationException("the build compiled no C# project");
            UseCompilerOf(projects);
            var stale = Stale(projects);
            if (stale.Count == 0) break;
            if (round > 0) throw new InvalidOperationException($"the build left no usable record of {stale[0].Name}");
            foreach (var project in stale) File.Delete(project.ArgumentsFile);
        }

        foreach (var configuration in options.Configurations)
        {
            var built = projects.Where(p => p.Configuration.Equals(configuration, StringComparison.OrdinalIgnoreCase)).Select(p => p.File).ToHashSet(Paths.Comparer);
            if ((options.Solution ?? OnlySolution(options.Root)) is { } solution && Project.Named(solution).FirstOrDefault(p => !built.Contains(p)) is { } missing)
                throw new Refused($"{Named(options, missing)} is in the solution, but the {configuration} build leaves it out");
        }
        return true;
    }

    // What `dotnet build` picks by itself. It refuses to choose between two.
    private static string? OnlySolution(string root) =>
        Directory.EnumerateFiles(root).FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".sln" or ".slnx");

    // MSBuild goes by file times. A file that is gone, or that arrived with an old time, is news it cannot see. NuGet goes by what its own settings were when it last chose.
    private static bool IsInvisible(string change, Dictionary<string, string> before, Memory memory) =>
        Path.GetFileName(change).Equals("NuGet.config", StringComparison.OrdinalIgnoreCase) || (Path.IsPathRooted(change) && (memory.Scope.Step is not null || !change.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) && !memory.Scope.IsOwn(change)
        && (!before.ContainsKey(change) || !File.Exists(change) || File.GetLastWriteTimeUtc(change) < memory.Taken));

    private static List<string> Moved(Dictionary<string, string> before, Dictionary<string, string> after, Scope scope) =>
        [.. Stamps.Changes(before, after, scope).Where(p => Path.IsPathRooted(p) && !scope.IsOwn(p) && scope.CanMatter(p) && !(Stamps.IsUnknown(before.GetValueOrDefault(p)) && Stamps.IsUnknown(after.GetValueOrDefault(p))))];

    // What this build asked for for the first time and is not there. If something came or went in that folder meanwhile, the build may have seen it.
    private static List<string> Lost(Dictionary<string, string> before, Dictionary<string, string> state, Scope scope, DateTime start, DateTime restored) =>
        [.. state.Where(s => s.Value == Stamps.Absent && !before.ContainsKey(s.Key) && scope.Inputs.Contains(s.Key) && !scope.IsOwn(s.Key)).Select(s => s.Key).AsParallel()
            .Where(p => ChangeTime.Of(Nearest(p)) is var at && at >= start - ChangeTime.Step && !(scope.IsImmutable(p) && at <= restored))];

    private static string Nearest(string path)
    {
        while (Path.GetDirectoryName(path) is { } folder && !Directory.Exists(path)) path = folder;
        return path;
    }

    // Also what was changed and put back, or came with an old date: MSBuild may have read what is no longer there.
    private static IEnumerable<string> Written(Dictionary<string, string> before, Dictionary<string, string> state, Scope scope, string root, DateTime start, DateTime restored)
    {
        var since = start - ChangeTime.Step;
        var files = state.Where(s => !s.Value.StartsWith(Stamps.Link, StringComparison.Ordinal)).Select(s => s.Key).Where(p => Path.IsPathRooted(p) && !scope.IsOwn(p) && !IsJustRestored(p)).ToList();
        // A folder that was away for a moment took its files along, and they do not show it. Its own list of files is as old as before.
        var folders = new HashSet<string>(Paths.Comparer);
        foreach (var file in files)
        {
            for (var folder = Path.GetDirectoryName(file); folder is not null && folders.Add(folder) && Paths.IsUnder(folder, root); folder = Path.GetDirectoryName(folder))
            {
            }
        }
        var away = folders.AsParallel().Where(f => Directory.Exists(f) && Directory.GetLastWriteTimeUtc(f) < since && ChangeTime.Of(f) >= since);
        return files.AsParallel().Where(p => ChangeTime.Of(p) >= since && scope.CanMatter(p) && !((scope.IsOnlyListed(p) || scope.IsImmutable(p)) && IsOnlyNamed(p, since))).Concat(away);

        // On a new machine NuGet unpacks the packages, and writes the settings it starts with, before the build itself begins to read.
        bool IsJustRestored(string file) => before.GetValueOrDefault(file, Stamps.Absent) == Stamps.Absent && ChangeTime.Of(file) <= restored && (scope.IsImmutable(file)
            || (Path.GetFileName(file).Equals("NuGet.Config", StringComparison.OrdinalIgnoreCase) && File.Exists(file) && string.Concat(File.ReadAllText(file).Where(c => !char.IsWhiteSpace(c))) == FirstSettings));
    }

    private const string FirstSettings = @"<?xmlversion=""1.0""encoding=""utf-8""?><configuration><packageSources><addkey=""nuget.org""value=""https://api.nuget.org/v3/index.json""protocolVersion=""3""/></packageSources></configuration>";

    // bun, pnpm and the Nix store link one file into many folders, and each link that comes or goes counts as a change of the file.
    // Had it been away from this folder, or been another file for a moment, the folder would show it.
    private static bool IsOnlyNamed(string file, DateTime since)
    {
        // What lies in .bin is a link to such a file.
        var real = Paths.Real(file);
        return ChangeTime.HasOtherNames(real) && File.GetLastWriteTimeUtc(real) < since && ChangeTime.Of(Path.GetDirectoryName(real)!) < since && ChangeTime.Of(Path.GetDirectoryName(file)!) < since;
    }

    private static string Named(Options options, string change) => Path.IsPathRooted(change) ? Paths.Shown(options.Root, change) : change;

    private static int Print(Options options, Scope? scope, List<Finding> findings, List<string> warnings)
    {
        if (options.Json is not null) File.WriteAllText(options.Json, JsonSerializer.Serialize(findings));
        var output = new StringBuilder();
        foreach (var warning in warnings) output.AppendLine(warning);
        var also = warnings.Count == 0 ? "" : $", {warnings.Count} compiler warning(s)";
        foreach (var f in findings) output.AppendLine($"{f.File}:{f.Line}: [{f.Pass}] {f.Rule}: {f.Message}");
        var of = scope is null ? "" : $"{scope.Folders.Count} projects, SDK {Path.GetFileName(scope.Sdk)}, {string.Join(" and ", options.Configurations)}: ";
        Console.Write(output.AppendLine(findings.Count == 0 ? $"✅ {of}no issues found{also}" : $"❌ {of}{findings.Count} issue(s){also}"));
        return findings.Count == 0 ? Clean : Found;
    }

    // The exact compiler that built the code: same language version, already precompiled.
    private static void UseCompilerOf(List<Project> projects)
    {
        var project = projects[0];
        if (projects.Find(p => p.RoslynDir != project.RoslynDir || p.Sdk != project.Sdk) is { } other)
            throw new Refused($"{other.Name} is built with the compiler in {other.RoslynDir} and {project.Name} with the one in {project.RoslynDir}. dncheck can only load one.");
        var wanted = Path.Combine(project.RoslynDir, "bincore");
        if (compiler is not null)
        {
            if (compiler != wanted) throw new InvalidOperationException($"the build used the compiler in {wanted}, and dncheck had loaded {compiler}");
            return;
        }
        compiler = wanted;
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = new[] { compiler, Path.Combine(project.Sdk, "DotnetTools", "dotnet-format") }.Select(f => Path.Combine(f, name.Name + ".dll")).FirstOrDefault(File.Exists);
            return path is null ? null : context.LoadFromAssemblyPath(path);
        };
    }

    private static string? compiler;

    // The compiler's types may only be touched after UseCompilerOf, so each step that needs them is a method of its own.

    // Whether the last build's compiler arguments still say it all: only the content of files that go straight to the compiler changed, or C# files came and went.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsEnough(string run, List<Project> projects, Scope scope, List<string> changes, Dictionary<string, string> now)
    {
        // The build's own part of what the compiler reads can be cleaned away.
        if (projects.SelectMany(p => p.Others).Any(f => scope.IsOwn(f) && !File.Exists(f))) return false;
        if (changes.Count == 0) return true;
        if (scope.Step is not null) return false;
        var direct = projects.SelectMany(p => p.Sources.Concat(p.Settings)).ToHashSet(Paths.Comparer);
        var other = projects.SelectMany(p => p.Read).Concat(scope.Imports).Concat(Build.Files(run, "content")).ToHashSet(Paths.Comparer);
        return changes.TrueForAll(c => Path.IsPathRooted(c) && now.GetValueOrDefault(c) != Stamps.Nowhere && !Stamps.IsUnknown(now.GetValueOrDefault(c)) && !other.Contains(c) && !scope.IsOwn(c) && !scope.IsImmutable(c) && ((direct.Contains(c) && File.Exists(c)) || IsOnlySource(c)));

        // In a folder with two names it belongs to whoever looks there by either.
        bool IsOnlySource(string file) => Path.GetExtension(file) == ".cs" && !Stamps.HasTwoNames(file, now) && !projects.Any(p => p.Settings.Contains(file, Paths.Comparer))
            && projects.TrueForAll(p => p.IsPlain(file, scope) || !(Paths.IsUnder(file, p.Folder) || p.Compiled.Contains(file)))
            && !scope.Imports.Concat(projects.Select(p => p.File)).Distinct(Paths.Comparer).Where(i => !Paths.IsUnder(i, Path.GetDirectoryName(Path.GetDirectoryName(scope.Sdk))!)).AsParallel().Any(i => Globs.CanTake(i, file, scope.IsImmutable(i), [.. scope.Folders.Where(f => Paths.IsUnder(file, f))]));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool NeedsRewrite(List<Project> projects, List<string> changes)
    {
        var sources = projects.SelectMany(p => p.Sources.Concat(p.Settings)).ToHashSet(Paths.Comparer);
        return changes.Exists(c => !sources.Contains(c) || !File.Exists(c));
    }

    // A project that nothing touched keeps its record, so MSBuild may skip it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void KeepRecords(List<Project> projects, Scope scope, List<string> changes, string run)
    {
        // A file that no project is known to read may set anything, in any of them.
        if (scope.Step is not null || changes.Any(c => scope.IsShared(c) || !projects.Exists(p => p.Inputs.Contains(c, Paths.Comparer)))) return;
        var changed = changes.ToHashSet(Paths.Comparer);
        foreach (var project in projects.Where(p => p.HasRecord && !p.IsDerived && !p.Inputs.Any(changed.Contains))) File.Copy(project.ArgumentsFile, Path.Combine(run, Path.GetFileName(project.ArgumentsFile)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<Project> Stale(List<Project> projects) => [.. projects.Where(p => !p.IsCurrent)];

    /// <param name="IsSure">A build says the same. Otherwise one is asked.</param>
    /// <param name="IsOld">It rests on what the last build knew.</param>
    private sealed record Problem(string Text, bool IsSure, bool IsOld = false);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsDirect(List<Project> projects, string file) => projects.Exists(p => p.Sources.Contains(file, Paths.Comparer));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (List<Finding> Findings, List<string> Warnings, List<string> Used, Problem? Problem, List<string> Changed, List<KeyValuePair<string, string>> Opened) Analyze(Options options, List<Project> projects, Scope scope, Dictionary<string, string> state, Store store, How way)
    {
        // Production is what the caller lists, or every project that is not a test project.
        bool Matches(string glob, Project project) => FileSystemName.MatchesSimpleExpression(glob, Paths.Shown(options.Root, project.File));
        if (options.Production.FirstOrDefault(glob => !projects.Any(p => Matches(glob, p))) is { } nothing)
            throw new Refused($"--production '{nothing}' matches no project, so nothing would be checked for it.");
        bool IsTest(Project project) => options.Production.Count > 0 ? !options.Production.Any(glob => Matches(glob, project)) : project.IsTest;

        // A full build has copied them itself.
        if (way != How.Full && projects.SelectMany(p => p.Copied).Distinct(Paths.Comparer).AsParallel().Where(f => !scope.IsOwn(f)).Select(f => (File: f, Trouble: Trouble(f))).Where(f => f.Trouble is not null && !IsBuilt(f.File)).OrderBy(f => f.File, StringComparer.Ordinal).ToList() is { Count: > 0 } stuck)
            return ([], [], [], new Problem(string.Join('\n', stuck.Select(f => $"error {f.Trouble}")), IsSure: false, IsOld: true), [], []);

        var ours = projects.SelectMany(p => new[] { p.Reference, p.Output, p.Built }).OfType<string>().ToHashSet(Paths.Comparer);
        foreach (var project in projects) project.CopyOwn(scope, ours);
        List<(string Name, Sheet Sheet)> made;
        try
        {
            made = new Compiler(projects, scope, state, store).Run().GetAwaiter().GetResult();
        }
        catch (Exception e) when (Inner<Changed>(e) is { } changed)
        {
            return ([], [], [], null, [changed.File], []);
        }
        catch (Exception e) when (Inner<BrokenCode>(e) is { } broken)
        {
            return ([], [], [], new Problem(broken.Message, broken.IsSure), [], []);
        }

        var findings = new List<Finding>();
        if (options.Lint) findings.AddRange(made.SelectMany(m => m.Sheet.Lint));
        if (options.DeadCode)
        {
            findings.AddRange(DeadCode.Report("dead-code/all", [.. made.Select(m => m.Sheet).Distinct()]));
            findings.AddRange(DeadCode.Report("dead-code/production", [.. made.Zip(projects).Where(m => !IsTest(m.Second)).Select(m => m.First.Sheet).Distinct()]));
        }
        var shown = findings.Select(f => f with { File = Paths.Shown(options.Root, f.File) }).Distinct()
            .OrderBy(f => f.Pass, StringComparer.Ordinal).ThenBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Rule, StringComparer.Ordinal).ThenBy(f => f.Message, StringComparer.Ordinal);
        return ([.. shown], [.. made.SelectMany(m => m.Sheet.Warnings).Distinct().Order(StringComparer.Ordinal)], [.. made.SelectMany(m => new[] { store.Sheet(m.Name), store.Assembly(m.Sheet.Reference) })], null, [], [.. made.SelectMany(m => m.Sheet.Opened)]);

        // Why a build could not copy this file.
        static string? Trouble(string file)
        {
            switch (ChangeTime.LookAt(file))
            {
                case Thing.Absent: return $"MSB3030: Could not copy the file \"{file}\" because it was not found.";
                case Thing.Folder: return $"MSB3025: The source file \"{file}\" is actually a directory.";
                case Thing.File:
                    try
                    {
                        using var content = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        return null;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        return $"MSB3021: Unable to copy file \"{file}\". {e.Message}";
                    }
                default: return $"MSB3021: Unable to copy file \"{file}\". It cannot be read.";
            }
        }

        // In the bin or obj of a normal build, where dncheck puts nothing.
        bool IsBuilt(string file) => projects.Exists(p => Paths.IsUnder(file, Path.Combine(p.Folder, "bin")) || Paths.IsUnder(file, Path.Combine(p.Folder, "obj")));

        static T? Inner<T>(Exception e)
            where T : Exception => All(e).OfType<T>().FirstOrDefault();
    }
}

public sealed record Options(string Root, string? Solution, List<string> Configurations, bool Build, bool Lint, bool DeadCode, bool Timing, string? Json, List<string> Production, bool Memory)
{
    public const string Usage = "usage: dncheck [folder or solution] [--memory] [--no-build] [--lint] [--dead-code] [--production 'App*/*.csproj']... [-c Release]... [--json file] [--timing]";

    /// <summary>The options that change the findings.</summary>
    public string Question => string.Join('|', this.Lint, this.DeadCode, string.Join(',', this.Production));

    public static Options? Parse(string[] args)
    {
        var root = Directory.GetCurrentDirectory();
        var configurations = new List<string>();
        bool build = true, lint = false, dead = false, timing = false, memory = false;
        string? json = null, solution = null;
        var production = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                // Nothing else can answer without a build.
                case "--no-build": build = false; memory = true; break;
                case "--memory": memory = true; break;
                case "--no-memory": memory = false; break;
                case "--lint": lint = true; break;
                case "--dead-code": dead = true; break;
                case "--timing": timing = true; break;
                case "-c" or "--configuration" when i + 1 < args.Length: configurations.Add(args[++i]); break;
                case "--production" when i + 1 < args.Length: production.Add(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = Path.GetFullPath(args[++i]); break;
                case var path when !path.StartsWith('-') && Directory.Exists(path): root = Path.GetFullPath(path); break;
                case var file when !file.StartsWith('-') && File.Exists(file):
                    solution = Path.GetFullPath(file);
                    root = Path.GetDirectoryName(solution)!;
                    break;
                default:
                    Console.Error.WriteLine($"❌ dncheck does not know '{args[i]}'\n{Usage}");
                    return null;
            }
        }
        if (!memory && !build)
        {
            Console.Error.WriteLine("❌ --no-build answers from what dncheck remembers, so it does not go with --no-memory");
            return null;
        }
        if (!lint && !dead) lint = dead = true;
        // Code between `#if DEBUG` counts, and so does code between `#if !DEBUG`.
        if (configurations.Count == 0) configurations.AddRange(["Release", "Debug"]);
        // The compiler reports real paths, so a root behind a link (macOS's /tmp and /var) must be one too.
        root = Paths.Real(root);
        if (solution is not null) solution = Path.Combine(root, Path.GetFileName(solution));
        return new Options(root, solution, configurations, build, lint, dead, timing, json, production, memory);
    }
}
