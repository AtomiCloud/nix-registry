using System.Diagnostics;

namespace DnCheck;

/// <summary>
/// Compiles only the projects an edit touched, with the compiler arguments of the last build and the SDK's own
/// compiler server. MSBuild would run exactly this command, after seconds of working out that it should.
/// </summary>
internal static class Recompile
{
    /// <summary>Whether compiling is all a build would do: only C# files that are nothing but source, in projects that others see through a reference assembly.</summary>
    public static bool IsEnough(List<Project> projects, Scope scope, List<string> changes)
    {
        if (changes.Any(scope.IsOwn)) return false;
        var sources = projects.SelectMany(p => p.Sources).ToHashSet(Paths.Comparer);
        var other = projects.SelectMany(p => p.Settings.Concat(p.Read)).ToHashSet(Paths.Comparer);
        if (changes.Any(c => !sources.Contains(c) || other.Contains(c) || !File.Exists(c) || scope.IsShared(c) || scope.IsImmutable(c))) return false;

        var touched = projects.Where(p => p.Sources.Any(s => changes.Contains(s, Paths.Comparer))).Select(p => p.Assembly).ToHashSet(Paths.Comparer);
        while (projects.FirstOrDefault(p => !touched.Contains(p.Assembly) && p.References.Any(r => touched.Contains(Path.GetFileName(r)))) is { } user) touched.Add(user.Assembly);
        var references = projects.Select(p => p.Reference).OfType<string>().ToHashSet(Paths.Comparer);
        return !projects.Any(p => p.Analyzers.Any(a => touched.Contains(Path.GetFileName(a))) || p.References.Any(r => touched.Contains(Path.GetFileName(r)) && !references.Contains(r)));
    }

    public static int Run(List<Project> projects, List<string> changes)
    {
        var changed = changes.ToHashSet(Paths.Comparer);
        var byReference = projects.Where(p => p.Reference is not null).ToDictionary(p => p.Reference!, Paths.Comparer);
        var done = new HashSet<Project>();
        foreach (var project in projects)
        {
            if (Visit(project) is not 0 and var failed) return failed;
        }
        return 0;

        int Visit(Project project)
        {
            if (!done.Add(project)) return 0;
            foreach (var reference in project.References)
            {
                if (byReference.TryGetValue(reference, out var other) && Visit(other) is not 0 and var failed) return failed;
            }
            if (!project.Sources.Concat(project.References).Any(changed.Contains)) return 0;
            if (Compile(project) is not 0 and var code) return code;
            if (Publish(project)) changed.Add(project.Reference!);
            return 0;
        }
    }

    // The compiler writes refint/X.dll. Projects that use X only need work when its public face really changed.
    private static bool Publish(Project project)
    {
        if (project.Reference is not { } target || project.Parsed.OutputRefFilePath is not { } name) return false;
        var fresh = Path.GetFullPath(name, project.Folder);
        if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(fresh))) return false;
        File.Copy(fresh, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
        return true;
    }

    // A compile that fails leaves the lint log of the last good one in place.
    private static int Compile(Project project)
    {
        var folder = Path.GetDirectoryName(project.ArgumentsFile)!;
        var response = Path.Combine(folder, "dncheck.rsp");
        var log = Path.Combine(folder, "dncheck.new.sarif");
        File.WriteAllLines(response, project.Arguments.Where(a => a != "/noconfig" && !a.StartsWith("/errorlog:", StringComparison.Ordinal)).Select(Quoted).Append($"/errorlog:\"{log},version=2.1\""));
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = project.Folder, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var argument in new[] { "exec", Path.Combine(project.RoslynDir, "bincore", "csc.dll"), "/shared", "/noconfig", "/nologo", "@" + response }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("the compiler did not start");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) Console.Error.Write(output);
        else File.Move(log, project.LintLog!, overwrite: true);
        return process.ExitCode;
    }

    // MSBuild hands over a source path as it is; in a response file a space would end it and a # would start a comment.
    private static string Quoted(string argument) => !argument.Contains('"') && (argument.Contains(' ') || argument.StartsWith('#')) ? $"\"{argument}\"" : argument;
}
