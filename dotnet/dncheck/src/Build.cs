using System.Diagnostics;

namespace DnCheck;

/// <summary>Runs MSBuild on the repository. The run folder receives one `.project` and one `.args` file per project, and the build log.</summary>
internal static class Build
{
    /// <param name="isFull">Runs every step and the compiler, for a repository whose build needs what it has built so far. Otherwise it stops where the compiler would start.</param>
    public static bool Run(Options options, Store store, string run, bool isFull)
    {
        // Until the answer is saved nobody can say what these files were made from.
        File.WriteAllText(store.Unfinished, "");
        foreach (var configuration in options.Configurations)
        {
            var start = Sdk.Start(options.Root, "build");
            start.Environment["MSBUILDLOGIMPORTS"] = "1";
            start.Environment[BuildLog.Busy] = store.Busy;
            if (options.Solution is { } solution) start.ArgumentList.Add(solution);
            string[] arguments =
            [
                "-c", configuration, "-v", "quiet", "-nologo", "-clp:ErrorsOnly;NoSummary",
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
            if (process.ExitCode != 0) return false;
        }
        return true;
    }

    private static string Attached(string file) => Path.Combine(AppContext.BaseDirectory, "build", file);

    /// <summary>The files of one kind that the build wrote down.</summary>
    public static HashSet<string> Files(string run, string kind) => Log(run, kind).Select(l => Path.GetFullPath(l[1])).ToHashSet(Paths.Comparer);

    /// <summary>The folders in which a new file can matter, and whether those below them count.</summary>
    public static Dictionary<string, bool> Watched(string run) => Log(run, "watch").GroupBy(l => Path.GetFullPath(l[1]), Paths.Comparer).ToDictionary(g => g.Key, g => g.Any(l => l[2] == "deep"), Paths.Comparer);

    /// <summary>Where a project file looks for files in a way dncheck cannot follow.</summary>
    public static List<string> Unclear(string run) => [.. Log(run, "unclear").Select(l => $"{l[1]} looks for '{l[2]}'").Distinct()];

    private static IEnumerable<string[]> Log(string run, string kind) =>
        Directory.EnumerateFiles(run, "*.log").SelectMany(File.ReadLines).Select(l => l.Split('\t')).Where(l => l[0] == kind);
}
