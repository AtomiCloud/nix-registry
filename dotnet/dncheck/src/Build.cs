using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DnCheck;

/// <summary>Runs MSBuild on the repository. The run folder receives one `.project` and one `.args` file per project, and the build log.</summary>
internal static class Build
{
    /// <param name="isFull">Runs every step and the compiler, for a repository whose build needs what it has built so far. Otherwise it stops where the compiler would start.</param>
    public static bool Run(Options options, string configuration, Store store, string run, bool isFull)
    {
        // Until the answer is saved nobody can say what these files were made from.
        File.WriteAllText(store.Unfinished, "");
        var start = Sdk.Start(options.Root, "build");
        start.Environment["MSBUILDLOGIMPORTS"] = "1";
        // A process this short never earns back what the runtime learns about it.
        start.Environment["DOTNET_TieredPGO"] = "0";
        start.Environment[BuildLog.Busy] = store.Busy;
        start.Environment[BuildLog.ForTurn] = store.Turn;
        if (options.Solution is { } solution) start.ArgumentList.Add(solution);
        string[] arguments =
        [
            "-c", configuration, "-v", "quiet", "-nologo", "-clp:ErrorsOnly;NoSummary",
            // Each of MSBuild's processes starts cold, so one per core is slower.
            $"-m:{Math.Clamp(Environment.ProcessorCount, 1, 8)}",
            // Everything goes to a folder of dncheck's own: a build before or after this one behaves as if this one had not run.
            $"-p:ArtifactsPath={store.Output}", "-p:UseArtifactsOutput=true", "-p:IncludeProjectNameInArtifactsPaths=true",
            $"-p:CustomBeforeDirectoryBuildProps={Attached("dncheck.props")}",
            $"-p:CustomAfterMicrosoftCommonTargets={Attached("dncheck.targets")}",
            $"-p:CustomAfterMicrosoftCommonCrossTargetingTargets={Attached("dncheck.outer.targets")}",
            $"-p:DnCheckRun={run}",
            $"-logger:{typeof(Build).Namespace}.BuildLog,{typeof(Build).Assembly.Location};{Path.Combine(run, configuration + ".log")}",
            // The analyzers run in dncheck.
            .. isFull ? new[] { "-p:RunAnalyzers=false", "-p:DnCheckFull=true" } : ["-t:DnCheck", "-p:ProjectReferenceBuildTargets=DnCheck", "-p:SkipCompilerExecution=true"],
        ];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        // A build that fails is done again in full, and that one says why.
        start.RedirectStandardOutput = !isFull;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        if (!isFull) process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    /// <summary>
    /// Whether the Debug build follows from the Release build: nothing outside the SDK asks which one it is. Then the SDK's own differences are all there is,
    /// and to the code that is only which of the symbols DEBUG and RELEASE is defined.
    /// </summary>
    public static bool IsDebugKnown(string run, string root, string? solution, string sdk)
    {
        if (solution is not null)
        {
            var text = File.ReadAllText(solution);
            // An old solution file lists every project for each. A new one only names what is special.
            if (Path.GetExtension(solution).Equals(".sln", StringComparison.OrdinalIgnoreCase)
                ? !Lines(text, "Debug").SetEquals(Lines(text, "Release").Select(l => l.Replace("Release", "Debug", StringComparison.OrdinalIgnoreCase)))
                : text.Contains("Debug", StringComparison.OrdinalIgnoreCase) || text.Contains("Release", StringComparison.OrdinalIgnoreCase)) return false;
        }
        var installed = Path.GetDirectoryName(Path.GetDirectoryName(sdk))!;
        return Files(run, "import").Concat(Files(run, "evaluated").Where(f => f.EndsWith("proj", StringComparison.OrdinalIgnoreCase) && File.Exists(f))).Concat(Directory.EnumerateFiles(run, "*.project").Select(p => File.ReadLines(p).First(l => l.StartsWith("project=", StringComparison.Ordinal))["project=".Length..]))
            .Concat(Scope.Responses(root)).Distinct(Paths.Comparer).Where(f => !Paths.IsUnder(f, installed) && !Paths.IsUnder(f, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))
            .AsParallel().All(f => File.Exists(f) && !Regex.IsMatch(Regex.Replace(File.ReadAllText(f), ForDebuggers, "", RegexOptions.IgnoreCase), Asks, RegexOptions.IgnoreCase));

        static HashSet<string> Lines(string text, string configuration) => [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains(configuration, StringComparison.OrdinalIgnoreCase))];
    }

    // These reach nothing but the .pdb and the machine code. And comments.
    private const string ForDebuggers = @"(?s)<!--.*?-->|<(DebugSymbols|DebugType|Optimize)\b[^>]*>[^<]*</\1>";

    // The configuration, what the SDK derives from it, or the symbols for more than adding to them.
    private const string Asks = $@"Condition\s*=\s*(?:""[^""]*{Either}|'[^']*{Either})|[`'][^`'<>]*{Either}[^`'<>]*[`']|[(,]\s*{Either}\s*[,)]|\$\(\s*(?:Configuration|ConfigurationName|Optimize|DebugSymbols|DebugType|DefineConstants(?!\)\s*[;<]))\b|""Configuration""|<Configuration>|\bConfiguration\s*=";

    // As a word that MSBuild compares with something. A file may well be named release.sh.
    private const string Either = @"\b(?:Debug|Release)\b";

    private static string Attached(string file) => Path.Combine(AppContext.BaseDirectory, "build", file);

    /// <summary>The files of one kind that the build wrote down.</summary>
    public static HashSet<string> Files(string run, string kind) => Log(run, kind).Select(l => Path.GetFullPath(l[1])).ToHashSet(Paths.Comparer);

    /// <summary>The folders in which a new file can matter, and whether those below them count.</summary>
    public static Dictionary<string, bool> Watched(string run) => Log(run, "watch").GroupBy(l => Path.GetFullPath(l[1]), Paths.Comparer).ToDictionary(g => g.Key, g => g.Any(l => l[2] == "deep"), Paths.Comparer);

    /// <summary>What project files look for in them, as full paths.</summary>
    public static List<string> Patterns(string run) => [.. Log(run, "watch").Select(l => l[3]).Distinct(StringComparer.Ordinal)];

    /// <summary>Where a project file looks for files in a way dncheck cannot follow.</summary>
    public static List<string> Unclear(string run) => [.. Log(run, "unclear").Select(l => $"{l[1]} looks for '{l[2]}'").Distinct()];

    /// <summary>A project file that reads a file which dncheck cannot name.</summary>
    public static string? Reader(string run) => Log(run, "step").Select(l => $"'{l[2]}' in {l[1]}").FirstOrDefault();

    /// <summary>When NuGet had put all packages in place, or the beginning of time.</summary>
    public static DateTime Restored(string run) => Log(run, "restored").Select(l => new DateTime(long.Parse(l[1], CultureInfo.InvariantCulture), DateTimeKind.Utc)).DefaultIfEmpty().Min();

    private static IEnumerable<string[]> Log(string run, string kind) =>
        Directory.EnumerateFiles(run, "*.log").SelectMany(File.ReadLines).Select(l => l.Split('\t')).Where(l => l[0] == kind);
}
