using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DnCheck;

/// <summary>Where an answer's inputs can come from. Learned from a build; before the first one only the root is known.</summary>
/// <param name="Watched">Folders that a project file searches, and whether those below them count.</param>
/// <param name="Unclear">Searches that dncheck cannot follow.</param>
internal sealed record Scope(
    List<string> Folders, HashSet<string> Own, HashSet<string> Inputs, HashSet<string> Imports, HashSet<string> Immutable, HashSet<string> Variables, Dictionary<string, bool> Watched, List<string> Unclear, string? Sdk)
{
    public static Scope Unknown => new([], [], [], [], [], [], [], [], null);

    /// <summary>JSON forgets how the sets compare.</summary>
    public Scope Restored() => this with
    {
        Own = new(this.Own, Paths.Comparer),
        Inputs = new(this.Inputs, Paths.Comparer),
        Imports = new(this.Imports, Paths.Comparer),
        Variables = new(this.Variables, StringComparer.OrdinalIgnoreCase),
    };

    public static Scope Of(List<Project> projects, string run, string root)
    {
        var sdk = projects[0].Sdk;
        var imports = Build.Files(run, "import");
        imports.UnionWith(Responses(root));
        // Package folders never change once written, nor does an SDK: their size and time say enough.
        var immutable = projects.Select(p => p.Packages).OfType<string>().Select(Path.TrimEndingDirectorySeparator)
            .Append(Path.GetDirectoryName(Path.GetDirectoryName(sdk))!).ToHashSet(Paths.Comparer);
        var folders = projects.Select(p => p.Folder).Distinct(Paths.Comparer).ToList();
        var own = projects.SelectMany(p => p.Own).Where(o => !folders.Any(f => Paths.Comparer.Equals(f, o) || Paths.IsUnder(f, o))).ToHashSet(Paths.Comparer);
        // Of what a build writes itself, only NuGet's choice can bring news.
        var inputs = projects.SelectMany(p => p.Inputs).Concat(imports).Concat(Build.Files(run, "probe")).Where(i => !own.Any(o => Paths.IsUnder(i, o)))
            .Concat(projects.Select(p => p.Restored).OfType<string>()).ToHashSet(Paths.Comparer);
        return new Scope(folders, own, inputs, imports, immutable, Mentioned(imports.Concat(projects.Select(p => p.File))), Build.Watched(run), Build.Unclear(run), sdk);
    }

    // MSBuild reads these before any project, and they can name others.
    private static IEnumerable<string> Responses(string root)
    {
        for (var folder = root; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var file = Path.Combine(folder, Stamps.ResponseFile);
            if (!File.Exists(file)) continue;
            yield return file;
            foreach (Match other in Regex.Matches(File.ReadAllText(file), @"(?:^|\s)@(\S+)")) yield return Path.GetFullPath(other.Groups[1].Value.Trim('"'), folder);
        }
    }

    // Any environment variable is a property to MSBuild, so the ones that count are those some project file or response file names.
    private static HashSet<string> Mentioned(IEnumerable<string> files) => files.AsParallel().Where(File.Exists)
        .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\$\(\s*(\w+)|GetEnvironmentVariable\(\W*(\w+)|%(\w+)%").Select(m => m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether this can change how any project is built, not only the projects that compile it.</summary>
    public bool IsShared(string path) => path.StartsWith("env:", StringComparison.Ordinal) || path.StartsWith("sdk:", StringComparison.Ordinal) || this.Imports.Contains(path)
        || Stamps.Inherited.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
        || Path.GetExtension(path).ToLowerInvariant() is ".props" or ".targets" or ".rsp" or ".sln" or ".slnx" or ".slnf";

    public bool IsOwn(string path) => this.Own.Any(o => Paths.IsUnder(path, o));

    public bool IsImmutable(string path) => this.Immutable.Any(i => Paths.IsUnder(path, i));

    /// <summary>Nobody wrote this file. A generator's own output has no place on disk.</summary>
    public bool IsGenerated(string path) => !Path.IsPathRooted(path) || this.IsOwn(path) || path.EndsWith(".g.cs", StringComparison.Ordinal) || path.EndsWith(".Designer.cs", StringComparison.Ordinal);
}

/// <summary>The state of everything that can change an answer: one short text per file, listed or absent, plus the SDK and the environment.</summary>
internal static class Stamps
{
    private const string Absent = "-";
    private const long Large = 8 << 20;

    public const string ResponseFile = "Directory.Build.rsp";

    // MSBuild, NuGet and the compiler look for these beside a project and in every folder above it.
    public static readonly string[] Inherited =
    [
        "Directory.Build.props", "Directory.Build.targets", ResponseFile, "Directory.Packages.props", "Directory.Solution.props", "Directory.Solution.targets",
        "global.json", "nuget.config", "NuGet.config", "NuGet.Config", ".editorconfig", ".globalconfig",
    ];

    public static Dictionary<string, string> Take(string root, Scope scope)
    {
        var files = new HashSet<string>(scope.Inputs, Paths.Comparer);
        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(Paths.Comparer);
        foreach (var (folder, isDeep) in scope.Watched.Where(w => !scope.Own.Contains(w.Key) && !scope.IsOwn(w.Key)))
        {
            if (!Directory.Exists(folder)) files.Add(folder);
            else if (isDeep) Walk(new DirectoryInfo(folder), inProject: true);
            else files.UnionWith(Directory.EnumerateFiles(folder));
        }
        foreach (var start in scope.Folders.Append(root)) Walk(new DirectoryInfo(start), inProject: false);

        // Files that would count if they appeared.
        var parents = new HashSet<string>(Paths.Comparer);
        foreach (var start in scope.Folders.Append(root).Concat(scope.Inputs.Where(i => i.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !scope.IsImmutable(i) && !scope.IsOwn(i)).Select(i => Path.GetDirectoryName(i)!)))
        {
            for (var folder = start; folder is not null && parents.Add(folder); folder = Path.GetDirectoryName(folder)) files.UnionWith(Inherited.Select(n => Path.Combine(folder, n)));
        }

        foreach (var (path, stamp) in files.AsParallel().Select(f => (f, Of(f, scope.Inputs.Contains(f), scope.IsImmutable(f))))) stamps[path] = stamp;
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (scope.Variables.Contains((string)variable.Key)) stamps["env:" + variable.Key] = Hash(Encoding.UTF8.GetBytes((string?)variable.Value ?? ""));
        }
        if (scope.Sdk is { } sdk)
        {
            stamps["sdk:version"] = Of(Path.Combine(sdk, ".version"), isInput: true, isImmutable: false);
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

    /// <summary>What differs, named as in the stamps. A clean of bin and obj is no difference.</summary>
    public static List<string> Changes(Dictionary<string, string> before, Dictionary<string, string> now, Scope scope) =>
        [.. before.Keys.Union(now.Keys, StringComparer.Ordinal).Where(k => (before.GetValueOrDefault(k, Absent), now.GetValueOrDefault(k, Absent)) is var (a, b) && a != b && !(b == Absent && scope.IsOwn(k)))];

    // Contents, not times: moving a file, or restoring one with its old time, must count, and touching one must not.
    public static string Of(string path, bool isInput, bool isImmutable)
    {
        try
        {
            if (!File.Exists(path)) return Absent;
            // The attributes of a link are its own, so ask the file behind it.
            var file = new FileInfo(path);
            file = file.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? file;
            return isImmutable || (!isInput && file.Length > Large) ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : file.Length == 0 ? "empty" : Hash(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes).AsSpan(0, 12));
}
