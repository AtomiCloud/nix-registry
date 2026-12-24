using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DnCheck;

/// <summary>What project files look for on disk: patterns, and files they only ask about.</summary>
internal static class Globs
{
    // What these hold never reaches the compiler, or is known from the build itself.
    private static readonly HashSet<string> Harmless = ["None", "Content", "Folder", "DefaultItemExcludes", "DefaultExcludesInProjectFolder", "DefaultItemExcludesInProjectFolder"];

    public enum Look
    {
        Pattern,

        /// <summary>Whether it is there decides something.</summary>
        Presence,

        /// <summary>What it says decides something.</summary>
        Content,
    }

    /// <summary>What a project file looks for when it is read, as written there.</summary>
    public static List<(string Text, Look Kind)> Looks(string file)
    {
        var looks = new List<(string, Look)>();
        foreach (var element in Read(file))
        {
            foreach (var name in new[] { "Include", "Project" })
            {
                foreach (var part in Parts(element.Attribute(name)?.Value)) looks.Add((part, Look.Pattern));
            }
            if (element.Attribute("Condition") is { } condition) looks.AddRange(Regex.Matches(condition.Value, @"Exists\s*\(\s*'([^']*)'").Select(m => (m.Groups[1].Value, Look.Presence)));
            if (element.AncestorsAndSelf().Any(e => e.Name.LocalName == "Target")) continue;
            foreach (var text in element.Attributes().Select(a => a.Value).Append(element.HasElements ? "" : element.Value))
            {
                // A path that is worked out by another function stays as it is, and so does not resolve.
                looks.AddRange(Contents.Matches(text).Select(m => (m.Groups["end"].Success ? m.Groups["path"].Value : m.Value, Look.Content)));
            }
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

    private static readonly Regex Contents = new(@"\$\(\[System\.IO\.(?:File|FileInfo|StreamReader)\]::(?!Exists)\w+\(\s*(?<q>['""`]?)(?<path>(?:\$\(\w+\)|[^,()'""`])*)\k<q>\s*(?<end>[,)])?", RegexOptions.IgnoreCase);

    // Tasks that read no file, or none that the compiler is given as it is.
    private static readonly HashSet<string> Known =
        ["Message", "Warning", "Error", "PropertyGroup", "ItemGroup", "OnError", "CallTarget", "MSBuild", "MakeDir", "RemoveDir", "Delete", "Touch", "WriteLinesToFile", "CreateItem", "CreateProperty", "AssignTargetPath", "ConvertToAbsolutePath", "FindUnderPath", "RemoveDuplicates"];

    // nixpkgs adds this to its SDKs for the Mac: it signs the host of an app. No code comes from it, whenever it runs, as long as the host is the SDK's own.
    private static readonly Regex Signing = new(@"^/nix/store/[^/\s""]+/bin/codesign (?:-f -s -|--remove-signature) ""(?:\$\(AppHostIntermediatePath\)|@\(FilesToBundle\)|\$\(PublishedSingleFilePath\))"" 2>&1$");
    private static readonly string[] Signed = ["AppHostIntermediatePath", "FilesToBundle", "PublishedSingleFilePath"];

    // Whoever waits for these comes after the compiler.
    private static readonly HashSet<string> Late = new(
        ["Build", "AfterBuild", "CoreBuild", "PostBuildEvent", "PrepareForRun", "CopyFilesToOutputDirectory", "AfterCompile", "CoreCompile", "Publish", "AfterPublish", "Pack", "VSTest", "Clean", "AfterClean", "Rebuild", "AfterRebuild"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The name of a step that may turn any file into something the compiler reads. Then only MSBuild can say what a change means.</summary>
    /// <param name="isPackage">It knows only the files that it is told of, so it counts when that is code.</param>
    public static string? Step(string file, string text, bool isPackage)
    {
        if (isPackage && !Code.IsMatch(text)) return null;
        foreach (var element in Read(file))
        {
            if (element.Name.LocalName == "PreBuildEvent" && element.Value.Trim().Length > 0) return "PreBuildEvent";
            if (Signed.Contains(element.Name.LocalName, StringComparer.OrdinalIgnoreCase)) return element.Name.LocalName;
            if (element.Name.LocalName != "Target" || (element.HasElements && element.Elements().All(e => e.Name.LocalName == "Exec" && !e.HasElements && Signing.IsMatch(e.Attribute("Command")?.Value ?? "")))) continue;
            var name = element.Attribute("Name")?.Value ?? "";
            var after = Parts(element.Attribute("AfterTargets")?.Value).ToList();
            if (element.Attribute("BeforeTargets") is null && (after.Count > 0 ? after.TrueForAll(Late.Contains) : Late.Contains(name))) continue;
            if (!isPackage && Contents.IsMatch(string.Join('\n', element.Descendants().SelectMany(e => e.Attributes().Select(a => a.Value).Append(e.Value))))) return name;
            if (element.Elements().Any(e => !Known.Contains(e.Name.LocalName) && (!isPackage || Code.IsMatch(e.ToString())))) return name;
        }
        return null;
    }

    private static readonly Regex Code = new(@"@\(\s*(Compile|AdditionalFiles|EditorConfigFiles)\b", RegexOptions.IgnoreCase);

    /// <summary>Every ending that some pattern asks for.</summary>
    public static HashSet<string> Endings(IEnumerable<string> texts) => texts.AsParallel().SelectMany(t => Regex.Matches(t, @"\*(\.\w+)\b").Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);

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
