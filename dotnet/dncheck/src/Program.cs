using System.Diagnostics;
using System.IO.Enumeration;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DnCheck;

/// <summary>One real `dotnet build` for each configuration, in which every project writes down its facts, and then one look at all of them together.</summary>
public static class Program
{
    private const int Clean = 0, Found = 1, Unchecked = 2, Broken = 3;

    public static int Main(string[] args)
    {
        if (args is ["--version"]) return Say($"dncheck {typeof(Program).Assembly.GetName().Version?.ToString(3)}", Clean);
        if (args.Any(a => a is "--help" or "-h")) return Say(Options.Usage, Clean);
        try
        {
            if (Options.Parse(args) is not { } options) return Unchecked;
            // An old answer must not pass for this one.
            if (options.Json is not null) File.Delete(options.Json);
            using var turn = Turn(options.Root);
            WaitForBuild(turn);
            return Check(options, turn);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            return Say($"❌ Could not check: {e.Message}", Unchecked);
        }
    }

    private static int Check(Options options, FileStream turn)
    {
        var facts = new List<(ILookup<string, string> Of, Sheet Sheet)>();
        var empty = new SortedSet<string>(StringComparer.Ordinal);
        var isStrict = Inputs.IsStrict(Path.GetDirectoryName(options.Solution) ?? options.Root);
        foreach (var configuration in options.Configurations)
        {
            for (var round = 1; ; round++)
            {
                var run = Directory.CreateTempSubdirectory("dncheck");
                try
                {
                    // Facts of something else are thrown away, and then MSBuild compiles again. A compiler that goes on running remembers libraries by their dates, so not by that one.
                    var passed = Build(options, configuration, run.FullName, round > 1, isStrict, turn);
                    var (found, others, idle, refusal, strict) = Read(options, run, passed);
                    // A step with nothing to do gives no warning, so here all steps have to run, each time.
                    if (passed && strict && !isStrict)
                    {
                        (isStrict, round) = (true, 0);
                        continue;
                    }
                    if (others.Count > 0 && round < 3) continue;
                    if (!passed) return Say($"❌ The {configuration} build failed, so nothing was checked.", Broken);
                    if (refusal is not null) return Say($"❌ Could not check: {refusal}", Unchecked);
                    if (others.Count > 0) return Say($"❌ Could not check: the compiler did not get what is there now.\n{string.Join('\n', others)}\nDid a file change while this ran? Then please run dncheck again.", Unchecked);
                    facts.AddRange(found);
                    empty.UnionWith(idle);
                    break;
                }
                finally
                {
                    run.Delete(recursive: true);
                }
            }
        }

        // Production is what the caller lists, or every project that is not a test project.
        bool Matches(string glob, ILookup<string, string> project) => FileSystemName.MatchesSimpleExpression(glob, Shown(options.Root, project["project"].First()));
        if (options.Production.Find(glob => !facts.Exists(f => Matches(glob, f.Of))) is { } nothing) return Say($"❌ Could not check: --production '{nothing}' matches no project, so nothing would be checked for it.", Unchecked);
        bool IsTest(ILookup<string, string> project) => options.Production.Count > 0 ? !options.Production.Exists(glob => Matches(glob, project)) : project["test"].First().Equals("true", StringComparison.OrdinalIgnoreCase);

        // A filter leaves projects out, and they may use what nobody here uses.
        var users = options.DeadCode && Whole(options.Solution) is { } whole ? Users.Of([.. Named(options.Solution)], [.. Named(whole)], facts) : Users.Nobody;
        var isJudged = options.DeadCode && users.Unclear is null;
        void Tell(string what, List<string> which)
        {
            if (which.Count > 0) Console.Error.WriteLine($"ℹ️ {what} ({which.Count}): {string.Join(", ", which.Take(5).Select(p => Shown(options.Root, p)))}{(which.Count > 5 ? " and others" : "")}");
        }
        Tell("Passed over, because these projects compile nothing", [.. empty]);
        Tell("Not looked at for dead code, because the filter does not name these projects", users.Unnamed);
        Tell("Only looked at for private dead code, because projects outside the filter use these; the whole solution shows the rest", users.Projects);
        Tell("Not looked at for dead code, because projects outside the filter compile these files too", users.Linked);

        var findings = (options.Lint ? facts.SelectMany(f => f.Sheet.Lint) : [])
            .Concat(isJudged ? DeadCode.Report("dead-code/all", [.. facts.Select(f => f.Sheet)], users) : [])
            .Concat(isJudged ? DeadCode.Report("dead-code/production", [.. facts.Where(f => !IsTest(f.Of)).Select(f => f.Sheet)], users) : [])
            .Select(f => f with { File = Shown(options.Root, f.File) }).Distinct()
            .OrderBy(f => f.Pass, StringComparer.Ordinal).ThenBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Rule, StringComparer.Ordinal).ThenBy(f => f.Message, StringComparer.Ordinal).ToList();
        if (options.Json is not null) File.WriteAllText(options.Json, JsonSerializer.Serialize(findings));
        var text = new StringBuilder();
        foreach (var f in findings) text.AppendLine($"{f.File}:{f.Line}: [{f.Pass}] {f.Rule}: {f.Message}");
        if (isStrict) Console.Error.WriteLine("ℹ️ Everything is built from nothing here, each time. MSBuild itself makes errors of warnings (-warnaserror, MSBuildTreatWarningsAsErrors or WarningsAsErrors), and a step that has nothing to do does not repeat its warnings.");
        var of = $"{facts.Select(f => f.Of["project"].First()).Distinct().Count()} projects, SDK {facts[0].Of["sdk"].First()}, {string.Join(" and ", options.Configurations)}: ";
        if (users.Unclear is not null) return Say($"{text}❌ Could not check for dead code: a project outside this filter may use what is here, and dncheck cannot tell. {users.Unclear}. Please check the whole solution, or only --lint.", Unchecked);
        return Say(text.Append(findings.Count == 0 ? $"✅ {of}no issues found" : $"❌ {of}{findings.Count} issue(s)").ToString(), findings.Count == 0 ? Clean : Found);
    }

    /// <summary>The facts of every project that was built, the projects whose facts belong to something else, those that compile nothing, and what no other build can mend.</summary>
    private static (List<(ILookup<string, string>, Sheet)> Facts, List<string> Others, List<string> Empty, string? Refusal, bool IsStrict) Read(Options options, DirectoryInfo run, bool passed)
    {
        Inputs.Forget();
        var compiled = run.EnumerateFiles("*.compiled").SelectMany(f => File.ReadLines(f.FullName)).ToHashSet(StringComparer.Ordinal);
        var records = run.EnumerateFiles("*.project").Select(f => About.Lines(File.ReadLines(f.FullName))).OrderBy(r => r["project"].First(), StringComparer.Ordinal).ToList();
        string Name(ILookup<string, string> record) => Shown(options.Root, record["project"].First());

        // What these use is unknown, so nothing can be called unused.
        if (records.Where(r => r["language"].First() != "C#").Select(Name).Distinct().ToList() is { Count: > 0 } other) return ([], [], [], $"{string.Join(", ", other)}: dncheck reads C# projects only.", false);
        if (records.FirstOrDefault(r => r["argument"].Contains("/skipanalyzers+")) is { } off) return ([], [], [], $"{Name(off)} switches analyzers off, with RunAnalyzers or RunAnalyzersDuringBuild, and dncheck is one.", false);
        if (records.FirstOrDefault(r => !Steps.GetOrAdd(r["step"].First(), IsKnown)) is { } strange) return ([], [], [], $"{Name(strange)} compiles with {strange["step"].First()}, and this dncheck was made for another SDK.", false);
        if (records.GroupBy(r => r["facts"].First(), StringComparer.Ordinal).FirstOrDefault(g => g.Select(r => string.Join('\n', r["argument"])).Distinct().Count() > 1) is { } twice) return ([], [], [], $"{Name(twice.First())} is built in more than one way into the same folder, {Path.GetDirectoryName(twice.Key)}.", false);

        if (options.DeadCode && records.SelectMany(r => r["library"].Select(l => (By: r, Library: l, Of: records.Find(o => IsFrom(o, l) && o["project"].First() != r["project"].First())))).FirstOrDefault(l => l.Of is not null) is { Of: not null } file)
            return ([], [], [], $"{Name(file.By)} uses the file {Shown(options.Root, file.Library)}, and {Name(file.Of)} makes it. Please refer to that project: a file does not say whose code it is, so what is used in it would be called unused.", false);

        // Without this it looks as if a file had changed.
        if (records.Find(r => File.Exists(r["facts"].First() + Facts.Failed)) is { } failed)
            throw new InvalidOperationException($"dncheck itself failed at {Name(failed)}. That is a fault of dncheck, not of your code. Please report it with this:\n{File.ReadAllText(failed["facts"].First() + Facts.Failed)}");

        var all = records.DistinctBy(r => r["facts"].First()).AsParallel().AsOrdered().Select(r => passed && !File.Exists(r["facts"].First()) ? (Of: r, Facts: (Sheet: null, Difference: Inputs.Code(r, () => Everything(options, r, run)))) : (Of: r, Facts: Load(r, compiled.Contains(r["facts"].First()), passed))).ToList();
        var read = all.Where(r => r.Facts != (null, null)).ToList();
        var empty = all.Where(r => r.Facts == (null, null)).Select(r => r.Of["project"].First()).ToList();
        var others = read.Where(r => r.Facts.Difference is not null).Select(r => $"   {Name(r.Of)}: {r.Facts.Difference}").ToList();
        // Those that the solution leaves out, and those that use our way in for themselves.
        var known = records.Select(r => r["project"].First()).ToHashSet(StringComparer.Ordinal);
        var silent = others.Count > 0 ? [] : Named(options.Solution).Concat(records.SelectMany(r => r["refers"]).Where(File.Exists)).Where(p => !known.Contains(p) && !CannotUse.Contains(Path.GetExtension(p))).Distinct().Order(StringComparer.Ordinal).Select(p => Shown(options.Root, p)).ToList();
        return ([.. read.Where(r => r.Facts.Sheet is not null).Select(r => (r.Of, r.Facts.Sheet!))], others, empty,
            silent.Count > 0 ? $"{string.Join(", ", silent)} left no facts. All that the solution names must be built." : records.Count == 0 ? "no project was built." : read.Count == 0 ? "no project here compiles anything." : null, records.Exists(Inputs.IsStrict));
    }

    private static bool IsFrom(ILookup<string, string> project, string library) => project["output"].First().Split('|') is [var folder, var name] && library.StartsWith(folder, StringComparison.Ordinal) && Path.GetFileName(library) == name;

    // These cannot use C# code.
    private static readonly HashSet<string> CannotUse = new(StringComparer.OrdinalIgnoreCase) { ".esproj", ".dcproj", ".sqlproj", ".wixproj", ".shproj" };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Steps = new();

    private static bool IsKnown(string step) => File.ReadAllText(step).Contains(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "build", "step.txt")).Trim(), StringComparison.Ordinal);

    private static (Sheet? Sheet, string? Difference) Load(ILookup<string, string> record, bool compiled, bool passed)
    {
        var facts = record["facts"].First();
        string? difference;
        try
        {
            var bytes = File.ReadAllBytes(facts);
            var sheet = Sheet.Load(new MemoryStream(bytes));
            difference = Inputs.Difference(record, bytes, sheet, compiled, passed);
            // The compiler gives a warning once, and MSBuild can make an error of it later. So what a build that failed has compiled is compiled again.
            if (difference is null && (passed || !compiled)) return (sheet, null);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException or BadImageFormatException)
        {
            difference = e.Message;
        }
        File.Delete(facts);
        return (null, difference);
    }

    // The project with all that it imports, as MSBuild puts it together. It takes a second, and is only asked for a project that left no facts.
    private static string Everything(Options options, ILookup<string, string> record, DirectoryInfo run)
    {
        var file = Path.Combine(run.FullName, $"{Guid.NewGuid()}.xml");
        var start = new ProcessStartInfo(Dotnet()) { WorkingDirectory = options.Root, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var argument in (string[])["msbuild", record["project"].First(), "-nologo", $"-pp:{file}", .. record["with"].Where(w => !w.EndsWith('=')).Select(w => $"-p:{w.Replace("%", "%25").Replace(";", "%3B").Replace(",", "%2C")}")]) start.ArgumentList.Add(argument);
        start.Environment.Remove("DOTNET_HOST_PATH");
        using var ask = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        ask.StandardOutput.ReadToEnd();
        ask.WaitForExit();
        return ask.ExitCode == 0 && File.Exists(file) ? File.ReadAllText(file) : "";
    }

    private static bool Build(Options options, string configuration, string run, bool isAgain, bool isStrict, FileStream turn)
    {
        var start = new ProcessStartInfo(Dotnet()) { WorkingDirectory = options.Root, UseShellExecute = false };
        string[] arguments = ["build", .. options.Solution is { } solution ? new[] { solution } : [], "-c", configuration, "-nologo", "-tl:off", "-noConsoleLogger", "-logger:ConsoleLogger,Microsoft.Build;Verbosity=quiet;NoSummary", $"-p:DnCheckRun={run}", .. isAgain ? new[] { "-p:UseSharedCompilation=false" } : [], .. isStrict ? new[] { "--no-incremental" } : []];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        // From the environment, so that a project's own setting wins. Then it leaves no facts, and that is an error.
        start.Environment["CustomAfterDirectoryBuildTargets"] = Path.Combine(AppContext.BaseDirectory, "build", "dncheck.targets");
        // Set by whoever started dncheck, and it may name another SDK.
        start.Environment.Remove("DOTNET_HOST_PATH");
        using var build = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        // A kill just before this leaves no number. Then the next run may meet that build, and says that the build failed.
        turn.SetLength(0);
        turn.Position = 0;
        turn.Write(Encoding.UTF8.GetBytes($"{build.Id} {DateTime.UtcNow.Ticks}"));
        turn.Flush();
        build.WaitForExit();
        return build.ExitCode == 0;
    }

    // The first one on the PATH. A process started as just "dotnet" would get the one that runs dncheck.
    private static string Dotnet() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(p => p.Length > 0)
        .Select(p => Path.GetFullPath(Path.Combine(p, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"))).FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("there is no dotnet on the PATH");

    // Two builds in one folder disturb each other. In small letters, because some disks know no others: at worst somebody waits for nothing.
    private static FileStream Turn(string root)
    {
        var file = Path.Combine(Path.GetTempPath(), $"dncheck-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToLowerInvariant())))[..24]}.lock");
        for (var waited = false; ; waited = true)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (File.Exists(file))
            {
                if (!waited) Console.Error.WriteLine("⏳ Another dncheck works here. Waiting for it.");
                Thread.Sleep(200);
            }
        }
    }

    // When only dncheck was killed, its build goes on without the lock. So the file of the lock says which build it is.
    private static void WaitForBuild(FileStream turn)
    {
        using var reader = new StreamReader(turn, leaveOpen: true);
        if (reader.ReadToEnd().Split(' ') is not [var id, var start] || !int.TryParse(id, out var number) || !long.TryParse(start, out var ticks)) return;
        try
        {
            using var build = Process.GetProcessById(number);
            // Another process can have the number by now.
            if ((build.StartTime.ToUniversalTime() - new DateTime(ticks, DateTimeKind.Utc)).Duration() > TimeSpan.FromSeconds(5) || HasEnded(number)) return;
            Console.Error.WriteLine($"⏳ A dncheck was stopped here, and its build goes on (process {number}). Waiting for it.");
            while (!build.WaitForExit(200) && !HasEnded(number)) { }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException)
        {
            // It has ended.
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine($"⚠️ A dncheck was stopped here, and its build may go on (process {number}): {e.Message}. Not waiting for it.");
        }
    }

    // In many containers nobody takes note of the end of a process that has lost its parent. Linux then keeps it, as a zombie, and for .NET it still runs.
    private static bool HasEnded(int process) => $"/proc/{process}/stat" is var file && File.Exists(file) && File.ReadAllText(file) is var stat && stat[(stat.LastIndexOf(')') + 1)..].StartsWith(" Z", StringComparison.Ordinal);

    /// <summary>Every project that a solution file names.</summary>
    private static IEnumerable<string> Named(string? solution)
    {
        if (solution is null) return [];
        var (kind, text) = (Path.GetExtension(solution).ToLowerInvariant(), File.ReadAllText(solution));
        if (kind is not (".sln" or ".slnf")) text = WebUtility.HtmlDecode(Regex.Replace(text, "<!--.*?-->", "", RegexOptions.Singleline));
        // What a filter names lies where its solution says.
        var from = Whole(solution) ?? solution;
        return Regex.Matches(text, "\"([^\"]+\\.\\w+proj)\"").Select(m => At(m.Groups[1].Value, from));
    }

    // The solution that a filter takes a part of.
    private static string? Whole(string? solution) => Path.GetExtension(solution)?.ToLowerInvariant() == ".slnf" && Regex.Match(File.ReadAllText(solution!), "\"path\"\\s*:\\s*\"([^\"]+)\"") is { Success: true } whole ? At(whole.Groups[1].Value, solution!) : null;

    private static string At(string name, string from) => Path.GetFullPath(name.Replace('\\', Path.DirectorySeparatorChar), Path.GetDirectoryName(from)!);

    private static string Shown(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    internal static int Say(string text, int code)
    {
        (code == Unchecked ? Console.Error : Console.Out).WriteLine(text);
        return code;
    }
}

internal sealed record Options(string Root, string? Solution, List<string> Configurations, bool Lint, bool DeadCode, string? Json, List<string> Production)
{
    public const string Usage = "usage: dncheck [folder or solution] [--lint] [--dead-code] [--production 'App*/*.csproj']... [-c Release]... [--json file]";

    public static Options? Parse(string[] args)
    {
        var target = Directory.GetCurrentDirectory();
        List<string> configurations = [], production = [];
        bool lint = false, dead = false;
        string? json = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--lint": lint = true; break;
                case "--dead-code": dead = true; break;
                case "-c" or "--configuration" when i + 1 < args.Length: configurations.Add(args[++i]); break;
                case "--production" when i + 1 < args.Length: production.Add(args[++i]); break;
                case "--json" when i + 1 < args.Length: json = Path.GetFullPath(args[++i]); break;
                case var path when !path.StartsWith('-') && Path.Exists(path): target = Path.GetFullPath(path); break;
                default:
                    Program.Say($"❌ dncheck does not know '{args[i]}'\n{Usage}", 2);
                    return null;
            }
        }
        if (!lint && !dead) lint = dead = true;
        // Code between `#if DEBUG` counts, and so does code between `#if !DEBUG`.
        if (configurations.Count == 0) configurations.AddRange(["Release", "Debug"]);
        var isFolder = Directory.Exists(target);
        // The system's own name for this folder, with every link on the way followed: the compiler uses that one.
        Directory.SetCurrentDirectory(isFolder ? target : Path.GetDirectoryName(target)!);
        var root = Directory.GetCurrentDirectory();
        // Without one, `dotnet build` picks the only solution or project itself, and refuses to choose between two.
        var solution = isFolder ? Directory.EnumerateFiles(root).FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".sln" or ".slnx") : Path.Combine(root, Path.GetFileName(target));
        return new Options(root, isFolder && solution is not null && Directory.EnumerateFiles(root).Count(f => Path.GetExtension(f).ToLowerInvariant() is ".sln" or ".slnx") > 1 ? null : solution, configurations, lint, dead, json, production);
    }
}
