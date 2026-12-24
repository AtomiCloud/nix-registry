using System.Diagnostics;
using System.Reflection;

namespace DnCheck;

/// <summary>dncheck cannot check this, whatever it remembers.</summary>
internal sealed class Refused(string why) : Exception(why);

/// <summary>The SDK this repository builds with: the first `dotnet` on the PATH and global.json decide, as for `dotnet build`.</summary>
internal static class Sdk
{
    private static readonly Version Oldest = new(8, 0, 400);

    /// <summary>The first one on the PATH. A process started as just "dotnet" would get the one that runs dncheck.</summary>
    public static string Dotnet => dotnet ??= (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(p => p.Length > 0).Select(p => Path.GetFullPath(Path.Combine(p, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"))).FirstOrDefault(File.Exists)
        ?? throw new Refused("there is no dotnet on the PATH");

    private static string? dotnet;

    public static ProcessStartInfo Start(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo(Dotnet) { WorkingDirectory = folder, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        // Set by whoever started dncheck, and it may name another SDK.
        start.Environment.Remove("DOTNET_HOST_PATH");
        return start;
    }

    /// <summary>Refuses an SDK whose compiler this dncheck cannot load.</summary>
    public static void Check(string root)
    {
        var start = Start(root, "--version");
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        var problem = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new Refused($"{Dotnet} has no SDK that fits this folder:\n{problem.Result}{text}");

        var version = Version.Parse(text.Split('-')[0]);
        var own = Version.Parse(BuiltWith.Split('-')[0]);
        if (version < Oldest) throw new Refused($"this folder builds with .NET SDK {text}. dncheck needs {Oldest} or newer.");
        if (version.Major != own.Major)
            throw new Refused($"this folder builds with .NET SDK {text} ({Dotnet}), and this dncheck was made for SDK {own.Major}. Use one made with that SDK: dncheck.override {{ dotnetPackage = ...; }}");
    }

    public static string BuiltWith { get; } = typeof(Sdk).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Sdk").Value!;
}
