using System.Text.Json;

namespace DnCheck;

/// <summary>Reads what the build's own analyzers already found, down to suggestion level.</summary>
internal static class LintLog
{
    public static IEnumerable<Finding> Read(string root, List<ProjectRecord> records)
    {
        foreach (var record in records)
        {
            var path = Path.Combine(record.RecordDir, "dncheck.sarif");
            if (!File.Exists(path)) throw new InvalidOperationException($"No analyzer log for {record.Name}; rebuild it.");
            using var log = JsonDocument.Parse(File.ReadAllBytes(path));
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
                    if (Workspace.IsGenerated(file)) continue;
                    yield return new Finding(
                        "lint",
                        id,
                        Path.GetRelativePath(root, file).Replace('\\', '/'),
                        place.GetProperty("region").GetProperty("startLine").GetInt32(),
                        result.GetProperty("message").GetProperty("text").GetString()!);
                }
            }
        }
    }
}
