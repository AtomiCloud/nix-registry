using System.Text.Json;

namespace DnCheck;

/// <summary>Reads what the build's own analyzers already found, down to suggestion level.</summary>
internal static class LintLog
{
    public static IEnumerable<Finding> Read(string root, List<Project> projects, Scope scope)
    {
        foreach (var project in projects)
        {
            if (project.Parsed.SkipAnalyzers || !project.Analyzers.Any(a => Path.GetFileName(a) == "Microsoft.CodeAnalysis.CSharp.CodeStyle.dll"))
                throw new InvalidOperationException($"{project.Name} was compiled without the style analyzers, so its lint log says nothing. Is RunAnalyzers or EnforceCodeStyleInBuild set on the command line or in Directory.Build.rsp?");
            using var log = JsonDocument.Parse(File.ReadAllBytes(project.LintLog!));
            foreach (var run in log.RootElement.GetProperty("runs").EnumerateArray())
            {
                foreach (var result in run.GetProperty("results").EnumerateArray())
                {
                    var id = result.GetProperty("ruleId").GetString()!;
                    if (!id.StartsWith("IDE", StringComparison.Ordinal)) continue;
                    if (result.TryGetProperty("suppressions", out var s) && s.GetArrayLength() > 0) continue;
                    if (!result.TryGetProperty("locations", out var locations) || locations.GetArrayLength() == 0) continue;
                    var place = locations[0].GetProperty("physicalLocation");
                    var file = new Uri(place.GetProperty("artifactLocation").GetProperty("uri").GetString()!).LocalPath;
                    if (Workspace.IsGenerated(file, scope)) continue;
                    yield return new Finding(
                        "lint",
                        id,
                        Paths.Shown(root, file),
                        place.GetProperty("region").GetProperty("startLine").GetInt32(),
                        result.GetProperty("message").GetProperty("text").GetString()!);
                }
            }
        }
    }
}
