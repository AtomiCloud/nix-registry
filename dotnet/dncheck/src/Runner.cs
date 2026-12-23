using System.Diagnostics;
using System.IO.Enumeration;

namespace DnCheck;

public sealed record Finding(string Pass, string Rule, string File, int Line, string Message);

internal static class Runner
{
    public static List<Finding> Run(Options options, List<Project> projects, Scope scope)
    {
        var watch = Stopwatch.StartNew();
        void Mark(string what)
        {
            if (options.Timing) Console.Error.WriteLine($"⏱ {what}: {watch.ElapsedMilliseconds} ms");
        }

        // Production is what the caller lists, or every project that is not a test project.
        bool Matches(string glob, Project project) => FileSystemName.MatchesSimpleExpression(glob, Paths.Shown(options.Root, project.File));
        if (options.Production.FirstOrDefault(glob => !projects.Any(p => Matches(glob, p))) is { } nothing)
            throw new InvalidOperationException($"--production '{nothing}' matches no project, so nothing would be checked for it.");
        bool IsTest(Project project) => options.Production.Count > 0 ? !options.Production.Any(glob => Matches(glob, project)) : project.IsTest;

        var findings = new List<Finding>();
        if (options.Lint)
        {
            findings.AddRange(LintLog.Read(options.Root, projects, scope));
            Mark("lint");
        }
        if (options.DeadCode)
        {
            var loaded = Workspace.Load(projects, IsTest);
            Mark("load");
            var usage = UsageCollector.Collect(loaded);
            Mark("usage");
            findings.AddRange(DeadCode.Report(options.Root, loaded, usage, scope, productionOnly: false));
            findings.AddRange(DeadCode.Report(options.Root, loaded, usage, scope, productionOnly: true));
            Mark("report");
        }
        return [.. findings.Distinct().OrderBy(f => f.Pass, StringComparer.Ordinal).ThenBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line)];
    }
}
