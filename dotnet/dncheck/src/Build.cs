using System.Diagnostics;

namespace DnCheck;

/// <summary>Builds the solution with the recording rules attached. The run folder receives one `.project` file per project, and the build log.</summary>
internal static class Build
{
    /// <param name="keep">Projects whose record still matches the files on disk. Every other project compiles again.</param>
    /// <param name="fromScratch">Some input is older than MSBuild's file times can show.</param>
    public static int Run(Options options, string output, string run, IEnumerable<string> keep, bool fromScratch)
    {
        Directory.CreateDirectory(Path.Combine(run, "keep"));
        foreach (var id in keep) File.WriteAllText(Path.Combine(run, "keep", id), "");

        var start = Sdk.Start(options.Root, "build");
        start.Environment["MSBUILDLOGIMPORTS"] = "1";
        if (options.Solution is { } solution) start.ArgumentList.Add(solution);
        string[] arguments =
        [
            "-c", options.Configuration, "-v", "quiet", "-nologo",
            // Everything goes to a folder of dncheck's own. In the usual obj, a later `dotnet build` would find a finished compile and stay silent about what this one tolerates.
            $"-p:ArtifactsPath={output}", "-p:UseArtifactsOutput=true", "-p:IncludeProjectNameInArtifactsPaths=true",
            $"-p:CustomBeforeDirectoryBuildProps={Path.Combine(AppContext.BaseDirectory, "build", "dncheck.props")}",
            $"-p:CustomAfterMicrosoftCommonTargets={Path.Combine(AppContext.BaseDirectory, "build", "dncheck.targets")}",
            $"-p:DnCheckRun={run}",
            $"-logger:{typeof(Build).Namespace}.BuildLog,{typeof(Build).Assembly.Location};{LogOf(run)}",
        ];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (fromScratch) start.ArgumentList.Add("--no-incremental");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>Every file the projects of this build imported.</summary>
    public static HashSet<string> Imports(string run) => Log(run, "import").Select(l => Path.GetFullPath(l[1])).ToHashSet(Paths.Comparer);

    /// <summary>The style findings that stopped a build, or null when anything else is broken as well.</summary>
    public static List<Finding>? StyleErrors(Options options, string run)
    {
        var errors = Log(run, "error").ToList();
        return errors.Count == 0 || errors.Any(e => !e[1].StartsWith("IDE", StringComparison.Ordinal))
            ? null
            : [.. errors.Select(e => new Finding("lint", e[1], Paths.Shown(options.Root, e[2]), int.Parse(e[3], System.Globalization.CultureInfo.InvariantCulture), e[4].Split(" (https://")[0]))];
    }

    private static IEnumerable<string[]> Log(string run, string kind) =>
        File.Exists(LogOf(run)) ? File.ReadLines(LogOf(run)).Select(l => l.Split('\t')).Where(l => l[0] == kind) : [];

    private static string LogOf(string run) => Path.Combine(run, "build.log");
}
