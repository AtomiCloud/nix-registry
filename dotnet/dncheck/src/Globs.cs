using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DnCheck;

/// <summary>What project files look for on disk: patterns, and files they only ask about.</summary>
internal static class Globs
{
    // What these hold never reaches the compiler, or is known from the build itself.
    private static readonly HashSet<string> Harmless = ["None", "Content", "Folder", "DefaultItemExcludes", "DefaultExcludesInProjectFolder", "DefaultItemExcludesInProjectFolder"];

    /// <summary>Patterns, and paths whose existence decides something, as written in the file.</summary>
    public static List<(string Text, bool IsPattern)> Looks(string file)
    {
        var looks = new List<(string, bool)>();
        foreach (var element in Read(file))
        {
            foreach (var name in new[] { "Include", "Project" })
            {
                foreach (var part in Parts(element.Attribute(name)?.Value)) looks.Add((part, true));
            }
            if (element.Attribute("Condition") is { } condition) looks.AddRange(Regex.Matches(condition.Value, @"Exists\s*\(\s*'([^']*)'").Select(m => (m.Groups[1].Value, false)));
        }
        return looks;
    }

    /// <summary>Whether a C# file that appears or goes can matter to this project file, beyond the SDK's own pattern.</summary>
    /// <param name="folders">The projects that have the file below them.</param>
    public static bool CanTake(string file, string path, bool isPackage, List<string> folders)
    {
        if (!File.Exists(file)) return false;
        if (!isPackage && File.ReadAllText(file).Contains(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) return true;
        return Read(file).Where(e => isPackage ? e.Name.LocalName == "Compile" : !Harmless.Contains(e.Name.LocalName))
            .SelectMany(e => e.Attributes().Where(a => a.Name.LocalName != "Condition").SelectMany(a => Parts(a.Value).Select(p => (Text: p, Where: a.Name.LocalName)))
                .Concat(e.HasElements ? [] : Parts(Expressions.Replace(e.Value, m => m.Value.Contains(".cs", StringComparison.OrdinalIgnoreCase) ? m.Value : "")).Select(p => (Text: p, Where: ""))))
            .Any(p => IsPattern(p.Text) && CanBeCode(p.Text, p.Where) && !(p.Where == "Remove" && !p.Text.AsSpan().ContainsAny("$@%") && !folders.Exists(f => Matches(p.Text, f, path))));

        // MSBuild itself only searches for what an item names. Anything else must at least look like C# files.
        static bool CanBeCode(string text, string where) => Path.GetExtension(text) is var end
            && (end.Equals(".cs", StringComparison.OrdinalIgnoreCase) || (where is "" or "Include" or "Exclude" or "Remove" or "Update" && (end.Length == 0 || IsPattern(end) || end.Contains('$'))));
    }

    // A regular expression has stars of its own.
    private static readonly Regex Expressions = new(@"\$\(\[System\.Text\.RegularExpressions\.Regex\]::(?>[^()]+|\((?<open>)|\)(?<-open>))*(?(open)(?!))\)", RegexOptions.IgnoreCase);

    public static bool IsPattern(string text) => text.Contains('*') || text.Contains('?');

    /// <summary>MSBuild's patterns: `**` is any number of folders.</summary>
    public static bool Matches(string patterns, string folder, string path)
    {
        var inside = Paths.Shown(folder, path);
        foreach (var part in Parts(patterns))
        {
            var pattern = Regex.Replace(Path.IsPathRooted(part) ? Paths.Shown(folder, part) : part.Replace('\\', '/'), "/+", "/");
            if (pattern.StartsWith("./", StringComparison.Ordinal)) pattern = pattern[2..];
            var regex = Regex.Escape(pattern).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
            if (Regex.IsMatch(inside, $"^{regex}$", RegexOptions.IgnoreCase)) return true;
        }
        return false;
    }

    private static IEnumerable<string> Parts(string? value) => (value ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static IEnumerable<XElement> Read(string file)
    {
        try
        {
            return XDocument.Load(file).Descendants();
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException)
        {
            return [];
        }
    }
}
