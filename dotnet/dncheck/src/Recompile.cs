using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;

namespace DnCheck;

/// <summary>
/// Compiles only the projects an edit touched, with the compiler arguments of the last build and the SDK's own
/// compiler server. MSBuild would run exactly this command, after seconds of working out that it should.
/// </summary>
internal static class Recompile
{
    public static int Run(Options options, List<ProjectRecord> records, List<string> edited)
    {
        var projects = records.Select(r => new Item(r)).ToList();
        var changed = edited.Select(f => Path.GetFullPath(f, options.Root)).ToHashSet(StringComparer.Ordinal);
        var byReference = projects.Where(p => p.Reference is not null).ToDictionary(p => p.Reference!, StringComparer.Ordinal);
        var done = new HashSet<Item>();
        foreach (var project in projects)
        {
            if (Visit(project) is not 0 and var failed) return failed;
        }
        return 0;

        int Visit(Item project)
        {
            if (!done.Add(project)) return 0;
            // File times as well as the edit: an earlier run may have stopped half way through.
            var built = File.GetLastWriteTimeUtc(Path.Combine(project.Record.RecordDir, "dncheck.args"));
            var stale = project.Sources.Any(s => changed.Contains(s) || File.GetLastWriteTimeUtc(s) > built);
            foreach (var reference in project.References)
            {
                if (!byReference.TryGetValue(reference, out var other) || other == project) continue;
                if (Visit(other) is not 0 and var failed) return failed;
                stale |= File.GetLastWriteTimeUtc(reference) > built;
            }
            if (!stale) return 0;
            if (Compile(project.Record) is not 0 and var code) return code;
            PublishReference(project);
            return 0;
        }
    }

    // The compiler writes refint/X.dll. Projects that use X only need work when its public face really changed.
    private static void PublishReference(Item project)
    {
        if (project.Reference is not { } target || project.Interim is not { } fresh || !File.Exists(fresh)) return;
        if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(fresh))) return;
        File.Copy(fresh, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
    }

    private static int Compile(ProjectRecord record)
    {
        var response = Path.Combine(record.RecordDir, "dncheck.rsp");
        File.WriteAllLines(response, record.Arguments.Where(a => a != "/noconfig"));
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(record.Path)!, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var argument in new[] { "exec", Path.Combine(record.RoslynDir, "bincore", "csc.dll"), "/shared", "/noconfig", "/nologo", "@" + response }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("the compiler did not start");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) Console.Error.Write(output);
        else File.SetLastWriteTimeUtc(Path.Combine(record.RecordDir, "dncheck.args"), DateTime.UtcNow);
        return process.ExitCode;
    }

    private sealed class Item
    {
        public Item(ProjectRecord record)
        {
            this.Record = record;
            var folder = Path.GetDirectoryName(record.Path)!;
            var arguments = CSharpCommandLineParser.Default.Parse(record.Arguments, folder, sdkDirectory: null);
            this.Sources = arguments.SourceFiles.Select(s => Path.GetFullPath(s.Path, folder)).ToHashSet(StringComparer.Ordinal);
            this.References = [.. arguments.MetadataReferences.Select(r => Path.GetFullPath(r.Reference, folder))];
            if (arguments.OutputRefFilePath is { } interim)
            {
                this.Interim = Path.GetFullPath(interim, folder);
                this.Reference = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(this.Interim)!)!, "ref", Path.GetFileName(this.Interim));
            }
            else if (arguments.OutputFileName is { } name) this.Reference = Path.GetFullPath(Path.Combine(arguments.OutputDirectory, name));
        }

        public ProjectRecord Record { get; }

        public HashSet<string> Sources { get; }

        public List<string> References { get; }

        public string? Interim { get; }

        public string? Reference { get; }
    }
}
