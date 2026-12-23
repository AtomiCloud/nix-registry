using System.Diagnostics;

namespace DnCheck;

/// <summary>Builds the solution with the recording rules attached; a build that is already up to date costs seconds.</summary>
internal static class Build
{
    public static string Targets => Path.Combine(AppContext.BaseDirectory, "build", "dncheck.targets");

    public static int Run(Options options)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = options.Root, UseShellExecute = false };
        start.ArgumentList.Add("build");
        if (options.Solution is { } solution) start.ArgumentList.Add(solution);
        foreach (var argument in new[] { "-c", options.Configuration, "-v", "quiet", "-nologo", $"-p:CustomAfterMicrosoftCommonTargets={Targets}" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        process.WaitForExit();
        return process.ExitCode;
    }
}
