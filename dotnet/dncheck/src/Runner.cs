using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using System.Text.Json;

namespace DnCheck;

public sealed record Finding(string Pass, string Rule, string File, int Line, string Message);

internal static class Runner
{
    public static (int Code, string Output) Run(Options options, List<ProjectRecord> records)
    {
        var watch = Stopwatch.StartNew();
        void Mark(string what)
        {
            if (options.Timing) Console.Error.WriteLine($"⏱ {what}: {watch.ElapsedMilliseconds} ms");
        }

        // Production is what the caller lists, or every project that is not a test project.
        bool IsTest(ProjectRecord record) => options.Production.Count > 0
            ? !options.Production.Any(glob => FileSystemName.MatchesSimpleExpression(glob, Path.GetRelativePath(options.Root, record.Path).Replace('\\', '/')))
            : record.IsTest;

        var findings = new List<Finding>();
        if (options.Lint)
        {
            findings.AddRange(LintLog.Read(options.Root, records));
            Mark("lint");
        }
        if (options.DeadCode)
        {
            var projects = Workspace.Load(records, IsTest);
            Mark("load");
            var usage = UsageCollector.Collect(projects);
            Mark("usage");
            findings.AddRange(DeadCode.Report(options.Root, projects, usage, productionOnly: false));
            findings.AddRange(DeadCode.Report(options.Root, projects, usage, productionOnly: true));
            Mark("report");
        }

        findings = [.. findings.Distinct().OrderBy(f => f.Pass, StringComparer.Ordinal).ThenBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line)];
        if (options.Json is not null) File.WriteAllText(options.Json, JsonSerializer.Serialize(findings));
        var output = new StringBuilder();
        foreach (var f in findings) output.AppendLine($"{f.File}:{f.Line}: [{f.Pass}] {f.Rule}: {f.Message}");
        output.AppendLine(findings.Count == 0
            ? $"✅ {records.Count} projects: no issues found"
            : $"❌ {records.Count} projects: {findings.Count} issue(s)");
        return (findings.Count == 0 ? 0 : 1, output.ToString());
    }
}
