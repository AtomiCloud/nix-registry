namespace DnCheck;

/// <summary>Refuses to judge code the build has not seen: a green answer from an old build would be a lie.</summary>
public static class Freshness
{
    public static List<string> Problems(string root, List<ProjectRecord> records)
    {
        var problems = new List<string>();
        var projects = new List<string>();
        var sources = new List<string>();
        Walk(root, projects, sources);

        var built = records.Select(r => Path.GetFullPath(r.Path)).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(projects.Where(p => !built.Contains(p)).Select(p => $"{Path.GetRelativePath(root, p)} has not been built"));

        // Longest folder first, so a nested project owns its own files.
        var folders = records
            .GroupBy(r => Path.GetDirectoryName(r.Path)! + Path.DirectorySeparatorChar)
            .Select(g => (Folder: g.Key, Built: g.Min(r => File.GetLastWriteTimeUtc(Path.Combine(r.RecordDir, "dncheck.args")))))
            .OrderByDescending(f => f.Folder.Length)
            .ToList();
        foreach (var source in sources)
        {
            var owner = folders.FirstOrDefault(f => source.StartsWith(f.Folder, StringComparison.Ordinal));
            // A shared file such as Directory.Build.props belongs to every project below it.
            var limit = owner.Folder is not null
                ? owner.Built
                : folders.Where(f => f.Folder.StartsWith(Path.GetDirectoryName(source)! + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    .Select(f => f.Built).DefaultIfEmpty(DateTime.MaxValue).Min();
            if (File.GetLastWriteTimeUtc(source) > limit) problems.Add($"{Path.GetRelativePath(root, source)} changed after the last build");
        }
        foreach (var record in records)
        {
            if (!File.Exists(Path.Combine(record.RecordDir, "dncheck.sarif"))) problems.Add($"{record.Name} has no analyzer log");
        }
        return problems;
    }

    public static List<string> Unbuilt(string root, List<ProjectRecord> records)
    {
        var projects = new List<string>();
        Walk(root, projects, []);
        var built = records.Select(r => Path.GetFullPath(r.Path)).ToHashSet(StringComparer.Ordinal);
        return [.. projects.Where(p => !built.Contains(p))];
    }

    private static void Walk(string directory, List<string> projects, List<string> sources)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) projects.Add(file);
            else if (!name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && name is not (".editorconfig" or ".globalconfig" or "Directory.Build.props" or "Directory.Build.targets" or "Directory.Packages.props")) continue;
            sources.Add(file);
        }
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(child);
            if (name is "bin" or "obj" or "node_modules" || name.StartsWith('.')) continue;
            Walk(child, projects, sources);
        }
    }
}
