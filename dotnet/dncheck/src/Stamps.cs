using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DnCheck;

/// <summary>Where an answer's inputs can come from. Learned from a build; before the first one only the root is known.</summary>
internal sealed record Scope(List<string> Folders, HashSet<string> Own, HashSet<string> Inputs, HashSet<string> Imports, HashSet<string> Immutable, HashSet<string> Variables, string? Sdk)
{
    public static Scope Unknown => new([], [], [], [], [], [], null);

    /// <summary>JSON forgets how the sets compare.</summary>
    public Scope Restored() => this with
    {
        Own = new(this.Own, Paths.Comparer),
        Inputs = new(this.Inputs, Paths.Comparer),
        Imports = new(this.Imports, Paths.Comparer),
        Variables = new(this.Variables, StringComparer.OrdinalIgnoreCase),
    };

    public static Scope Of(List<Project> projects, HashSet<string> imports)
    {
        var sdk = Path.GetDirectoryName(projects[0].RoslynDir)!;
        // Package folders never change once written, nor does an SDK: their size and time say enough.
        var immutable = projects.Select(p => p.Packages).OfType<string>().Select(Path.TrimEndingDirectorySeparator)
            .Append(Path.GetDirectoryName(Path.GetDirectoryName(sdk))!).ToHashSet(Paths.Comparer);
        var folders = projects.Select(p => p.Folder).Distinct(Paths.Comparer).ToList();
        var own = projects.SelectMany(p => p.Own).Where(o => !folders.Any(f => Paths.Comparer.Equals(f, o) || Paths.IsUnder(f, o))).ToHashSet(Paths.Comparer);
        return new Scope(folders, own, projects.SelectMany(p => p.Inputs).Concat(imports).ToHashSet(Paths.Comparer), imports, immutable, Mentioned(imports.Concat(projects.Select(p => p.File))), sdk);
    }

    // Any environment variable is a property to MSBuild, so the ones that count are those some project file names.
    private static HashSet<string> Mentioned(IEnumerable<string> files) => files.AsParallel().Where(File.Exists)
        .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\$\(\s*(\w+)|GetEnvironmentVariable\(\W*(\w+)").Select(m => m.Groups[1].Value + m.Groups[2].Value))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether this can change how any project is built, not only the projects that compile it.</summary>
    public bool IsShared(string path) => path.StartsWith("env:", StringComparison.Ordinal) || path.StartsWith("sdk:", StringComparison.Ordinal) || this.Imports.Contains(path)
        || Stamps.Inherited.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
        || Path.GetExtension(path).ToLowerInvariant() is ".props" or ".targets" or ".rsp" or ".sln" or ".slnx" or ".slnf";

    public bool IsOwn(string path) => this.Own.Any(o => Paths.IsUnder(path, o));

    public bool IsImmutable(string path) => this.Immutable.Any(i => Paths.IsUnder(path, i));
}

/// <summary>The state of everything that can change an answer: one short text per file, listed or absent, plus the SDK and the environment.</summary>
internal static class Stamps
{
    private const string Absent = "-";
    private const long Large = 8 << 20;

    // MSBuild, NuGet and the compiler look for these beside a project and in every folder above it.
    public static readonly string[] Inherited =
    [
        "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "Directory.Solution.props", "Directory.Solution.targets",
        "global.json", "nuget.config", "NuGet.config", "NuGet.Config", ".editorconfig", ".globalconfig",
    ];

    public static Dictionary<string, string> Take(string root, Scope scope)
    {
        var files = new HashSet<string>(scope.Inputs, Paths.Comparer);
        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(Paths.Comparer);
        foreach (var start in scope.Folders.Append(root)) Walk(new DirectoryInfo(start), inProject: false);

        // Files that would count if they appeared.
        var parents = new HashSet<string>(Paths.Comparer);
        foreach (var start in scope.Folders.Append(root).Concat(scope.Inputs.Where(i => i.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !scope.IsImmutable(i) && !scope.IsOwn(i)).Select(i => Path.GetDirectoryName(i)!)))
        {
            for (var folder = start; folder is not null && parents.Add(folder); folder = Path.GetDirectoryName(folder)) files.UnionWith(Inherited.Select(n => Path.Combine(folder, n)));
        }

        foreach (var (path, stamp) in files.AsParallel().Select(f => (f, Of(f, scope.IsImmutable(f))))) stamps[path] = stamp;
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (scope.Variables.Contains((string)variable.Key)) stamps["env:" + variable.Key] = Hash(Encoding.UTF8.GetBytes((string?)variable.Value ?? ""));
        }
        if (scope.Sdk is { } sdk)
        {
            stamps["sdk:version"] = Of(Path.Combine(sdk, ".version"), sizeAndTime: false);
            stamps["sdk:installed"] = Directory.Exists(sdk) ? string.Join(' ', Directory.EnumerateDirectories(Path.GetDirectoryName(sdk)!).Select(Path.GetFileName).Order(StringComparer.Ordinal)) : Absent;
        }
        return stamps;

        void Walk(DirectoryInfo folder, bool inProject)
        {
            if (!seen.Add(folder.LinkTarget is null ? folder.FullName : folder.ResolveLinkTarget(returnFinalTarget: true)!.FullName)) return;
            var entries = folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }).ToList();
            var hasProject = entries.Any(e => e.Extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase));
            inProject |= hasProject;
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo child)
                {
                    if (scope.Own.Contains(child.FullName) || (child.Name.StartsWith('.') && child.Name != ".config")) continue;
                    if (child.Name is "bin" or "obj" && hasProject && !scope.Folders.Contains(folder.FullName, Paths.Comparer)) continue;
                    // A project's own patterns look everywhere below it. Elsewhere a package folder or a link says nothing about the code.
                    if (inProject || (child.Name != "node_modules" && child.LinkTarget is null)) Walk(child, inProject);
                }
                else if (entry.Extension is not (".md" or ".trx" or ".log")) files.Add(entry.FullName);
            }
        }
    }

    /// <summary>What differs, named as in the stamps.</summary>
    public static List<string> Changes(Dictionary<string, string> before, Dictionary<string, string> now) =>
        [.. before.Keys.Union(now.Keys, StringComparer.Ordinal).Where(k => before.TryGetValue(k, out var a) != now.TryGetValue(k, out var b) || a != b)];

    // Contents, not times: moving a file, or restoring one with its old time, must count, and touching one must not.
    private static string Of(string path, bool sizeAndTime)
    {
        try
        {
            // The attributes of a link are its own, so ask the file behind it.
            var file = new FileInfo(path);
            file = file.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? file;
            if (!file.Exists) return Absent;
            return sizeAndTime || file.Length > Large ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : file.Length == 0 ? "empty" : Hash(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 12));
}
