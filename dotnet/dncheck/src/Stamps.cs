using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DnCheck;

/// <summary>Where an answer's inputs can come from. Learned from a build; before the first one only the root is known.</summary>
/// <param name="Watched">Folders that a project file searches, and whether those below them count.</param>
/// <param name="Patterns">What it searches them for.</param>
/// <param name="Endings">Every file name ending that some project file has a pattern for, those of the SDK and of packages too.</param>
/// <param name="Step">A step of this repository's own, or of a package that looks at code, that runs before the compiler and may read any file.</param>
/// <param name="Unclear">Searches that dncheck cannot follow.</param>
internal sealed record Scope(
    List<string> Folders, HashSet<string> Own, HashSet<string> Inputs, HashSet<string> Imports, HashSet<string> Immutable, HashSet<string> Variables, Dictionary<string, bool> Watched, List<string> Patterns, HashSet<string> Endings, string? Step, List<string> Unclear, string? Sdk)
{
    public static Scope Unknown => new([], [], [], [], [], [], [], [], [], null, [], null);

    /// <summary>JSON forgets how the sets compare.</summary>
    public Scope Restored() => this with
    {
        Own = new(this.Own, Paths.Comparer),
        Inputs = new(this.Inputs, Paths.Comparer),
        Imports = new(this.Imports, Paths.Comparer),
        Variables = new(this.Variables, StringComparer.OrdinalIgnoreCase),
        Endings = new(this.Endings, StringComparer.OrdinalIgnoreCase),
    };

    /// <param name="output">Where dncheck lets the build write.</param>
    public static Scope Of(List<Project> projects, string run, string root, string output)
    {
        var sdk = projects[0].Sdk;
        var imports = Build.Files(run, "import");
        var evaluated = Build.Files(run, "evaluated").Where(File.Exists).ToList();
        imports.UnionWith(Responses(root));
        // Package folders never change once written, nor does an SDK: their size and time say enough.
        var immutable = projects.Select(p => p.Packages).OfType<string>().Select(Path.TrimEndingDirectorySeparator)
            .Append(Path.GetDirectoryName(Path.GetDirectoryName(sdk))!).ToHashSet(Paths.Comparer);
        var folders = projects.Select(p => p.Folder).Distinct(Paths.Comparer).ToList();
        var own = projects.SelectMany(p => p.Own).Append(output).Where(o => !folders.Any(f => Paths.Comparer.Equals(f, o) || Paths.IsUnder(f, o))).ToHashSet(Paths.Comparer);
        // Of what a build writes itself, only NuGet's choice can bring news.
        var inputs = projects.SelectMany(p => p.Inputs).Concat(imports).Concat(evaluated).Concat(Build.Files(run, "probe")).Concat(Build.Files(run, "content")).Where(i => !own.Any(o => Paths.IsUnder(i, o)))
            .Concat(projects.Select(p => p.Restored).OfType<string>()).ToHashSet(Paths.Comparer);
        var files = imports.Concat(evaluated).Concat(projects.Select(p => p.File)).Distinct(Paths.Comparer).AsParallel().Where(File.Exists).Select(f => (Path: f, Text: File.ReadAllText(f))).ToList();
        var installed = Path.GetDirectoryName(Path.GetDirectoryName(sdk))!;
        var step = files.Where(f => !Paths.IsUnder(f.Path, installed) && !own.Any(o => Paths.IsUnder(f.Path, o)) && !Paths.IsUnder(f.Path, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))
            .Select(f => Globs.Step(f.Path, f.Text, immutable.Any(i => Paths.IsUnder(f.Path, i))) is { } name ? $"'{name}' in {Path.GetFileName(f.Path)}" : null).FirstOrDefault(n => n is not null) ?? Build.Reader(run);
        return new Scope(folders, own, inputs, imports, immutable, Mentioned(files.Select(f => f.Text)), Build.Watched(run), Build.Patterns(run), Globs.Endings(files.Select(f => f.Text)), step, Build.Unclear(run), sdk);
    }

    // MSBuild reads these before any project, and they can name others.
    public static IEnumerable<string> Responses(string root)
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
    private static HashSet<string> Mentioned(IEnumerable<string> texts) => texts.AsParallel()
        .SelectMany(t => Regex.Matches(t, @"\$\(\s*(\w+)|GetEnvironmentVariable\(\W*(\w+)|%(\w+)%").Select(m => m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether this can change how any project is built, not only the projects that compile it.</summary>
    public bool IsShared(string path) => path.StartsWith("env:", StringComparison.Ordinal) || path.StartsWith("sdk:", StringComparison.Ordinal) || this.Imports.Contains(path)
        || Stamps.Inherited.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
        || Path.GetExtension(path).ToLowerInvariant() is ".props" or ".targets" or ".rsp" or ".sln" or ".slnx" or ".slnf";

    /// <summary>Whether a file that is written while dncheck runs can make its answer wrong. The log it writes itself cannot. The next run asks MSBuild about every file.</summary>
    public bool CanMatter(string path) => this.Step is not null || this.Unclear.Count > 0 || this.Inputs.Contains(path) || this.IsShared(path) || Path.GetExtension(path) is not { Length: > 1 } ending || this.Endings.Contains(ending)
        || this.Patterns.Exists(p => Globs.Matches(p, Path.GetPathRoot(path)!, path));

    /// <summary>A build looks whether this file is there, and for no more.</summary>
    public bool IsOnlyListed(string path) => this.Step is null && this.Unclear.Count == 0 && !this.Inputs.Contains(path) && (!this.IsShared(path) || IsNamedWhenRead(path));

    // Had a build read one of these, it would be among the inputs. The others are read without a word.
    private static bool IsNamedWhenRead(string path) => Path.GetExtension(path).ToLowerInvariant() is ".props" or ".targets" or ".editorconfig" or ".globalconfig";

    public bool IsOwn(string path) => this.Own.Any(o => Paths.IsUnder(path, o));

    public bool IsImmutable(string path) => this.Immutable.Any(i => Paths.IsUnder(path, i));

    /// <summary>Nobody wrote this file. A generator's own output has no place on disk.</summary>
    public bool IsGenerated(string path) => !Path.IsPathRooted(path) || this.IsOwn(path) || path.EndsWith(".g.cs", StringComparison.Ordinal) || path.EndsWith(".Designer.cs", StringComparison.Ordinal);
}

/// <summary>The state of everything that can change an answer: one short text per file, listed or absent, plus the SDK and the environment.</summary>
internal static class Stamps
{
    private const string Absent = "-";

    /// <summary>What the stamp of a folder starts with that is reached under another name already. That name's real path follows.</summary>
    public const string Link = "link:";

    public const string ResponseFile = "Directory.Build.rsp";

    // MSBuild, NuGet and the compiler look for these beside a project and in every folder above it.
    public static readonly string[] Inherited =
    [
        "Directory.Build.props", "Directory.Build.targets", ResponseFile, "Directory.Packages.props", "Directory.Solution.props", "Directory.Solution.targets",
        "global.json", "nuget.config", "NuGet.config", "NuGet.Config", ".editorconfig", ".globalconfig",
    ];

    // NuGet and MSBuild look at these without a project file that says so.
    private static readonly string[] Tools = ["NUGET_", "MSBUILD", "DOTNET_MSBUILD_"];

    public static Dictionary<string, string> Take(string root, Scope scope)
    {
        var files = new HashSet<string>(scope.Inputs, Paths.Comparer);
        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new Dictionary<string, string>(Paths.Comparer);
        foreach (var (folder, isDeep) in scope.Watched.Where(w => !scope.Own.Contains(w.Key) && !scope.IsOwn(w.Key)))
        {
            if (!Directory.Exists(folder)) files.Add(folder);
            else if (isDeep) Walk(new DirectoryInfo(folder), Paths.Real(folder), inProject: true);
            else files.UnionWith(Directory.EnumerateFiles(folder));
        }
        foreach (var start in scope.Folders.Append(root)) Walk(new DirectoryInfo(start), Paths.Real(start), inProject: false);

        // Files that would count if they appeared.
        var parents = new HashSet<string>(Paths.Comparer);
        foreach (var start in scope.Folders.Append(root).Concat(scope.Inputs.Where(i => i.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !scope.IsImmutable(i) && !scope.IsOwn(i)).Select(i => Path.GetDirectoryName(i)!)))
        {
            for (var folder = start; folder is not null && parents.Add(folder); folder = Path.GetDirectoryName(folder)) files.UnionWith(Inherited.Select(n => Path.Combine(folder, n)));
        }

        foreach (var (path, stamp) in files.AsParallel().Select(f => (f, Of(f, scope.IsImmutable(f))))) stamps[path] = stamp;
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            var name = (string)variable.Key;
            if (scope.Variables.Contains(name) || Tools.Any(t => name.StartsWith(t, StringComparison.OrdinalIgnoreCase))) stamps["env:" + variable.Key] = Hash(Encoding.UTF8.GetBytes((string?)variable.Value ?? ""));
        }
        if (scope.Sdk is { } sdk)
        {
            stamps["sdk:version"] = Of(Path.Combine(sdk, ".version"), isImmutable: false);
            foreach (var home in Homes(root).Append(Path.GetDirectoryName(sdk)!).Distinct(Paths.Comparer))
                stamps["sdk:installed:" + home] = Directory.Exists(home) ? string.Join(' ', Directory.EnumerateDirectories(home).Select(Path.GetFileName).Order(StringComparer.Ordinal)) : Absent;
        }
        return stamps;

        void Walk(DirectoryInfo folder, string real, bool inProject)
        {
            if (!seen.TryAdd(real, folder.FullName))
            {
                // Once is enough to see a change in it, and to follow no circle. That it goes by this name too can matter just as much.
                if (!Paths.Comparer.Equals(seen[real], folder.FullName)) stamps[folder.FullName] = Link + real;
                return;
            }
            var entries = folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }).ToList();
            var hasProject = entries.Any(e => e.Extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase));
            inProject |= hasProject;
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo child)
                {
                    if (scope.Own.Contains(child.FullName)) continue;
                    if ((child.Name.StartsWith('.') && child.Name != ".config") || (child.Name is "bin" or "obj" && hasProject && !scope.Folders.Contains(folder.FullName, Paths.Comparer)))
                    {
                        // Only what a project file's own pattern finds there counts.
                        if (scope.Patterns.Exists(p => Reaches(p, child.FullName))) files.UnionWith(child.EnumerateFiles("*", Everywhere).Select(f => f.FullName).Where(f => scope.Patterns.Exists(p => Globs.Matches(p, Path.GetPathRoot(f)!, f))));
                        continue;
                    }
                    // A project's own patterns look everywhere below it. Elsewhere a package folder or a link says nothing about the code.
                    if (inProject || (child.Name != "node_modules" && child.LinkTarget is null)) Walk(child, child.LinkTarget is null ? Path.Combine(real, child.Name) : Paths.Real(child.FullName), inProject);
                }
                else files.Add(entry.FullName);
            }
        }

        static bool Reaches(string pattern, string folder) => pattern.IndexOfAny(['*', '?']) is var end and >= 0 && Path.GetDirectoryName(pattern[..end] + "x") is { } start && (Paths.IsUnder(folder, start) || Paths.IsUnder(start, folder) || Paths.Comparer.Equals(start, folder));
    }

    /// <summary>Whether this file lies in a folder that is reached under two names.</summary>
    public static bool HasTwoNames(string file, Dictionary<string, string> stamps)
    {
        var links = stamps.Values.Where(s => s.StartsWith(Link, StringComparison.Ordinal)).Select(s => s[Link.Length..]).ToHashSet(Paths.Comparer);
        return links.Count > 0 && links.Any(l => Paths.IsUnder(Path.Combine(Paths.Real(Path.GetDirectoryName(file)!), Path.GetFileName(file)), l));
    }

    // Where `dotnet` looks for SDKs: beside itself, and where global.json tells it to.
    private static IEnumerable<string> Homes(string root)
    {
        yield return Path.Combine(Path.GetDirectoryName(new FileInfo(Sdk.Dotnet).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Sdk.Dotnet)!, "sdk");
        for (var folder = root; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var file = Path.Combine(folder, "global.json");
            if (!File.Exists(file)) continue;
            foreach (Match path in Regex.Matches(Regex.Match(File.ReadAllText(file), @"""paths""\s*:\s*\[([^\]]*)\]").Groups[1].Value, @"""([^""]+)""")) yield return Path.GetFullPath(Path.Combine(path.Groups[1].Value, "sdk"), folder);
            yield break;
        }
    }

    private static readonly EnumerationOptions Everywhere = new() { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = true };

    /// <summary>What differs, named as in the stamps. A clean of bin and obj is no difference.</summary>
    public static List<string> Changes(Dictionary<string, string> before, Dictionary<string, string> now, Scope scope) =>
        [.. before.Keys.Union(now.Keys, StringComparer.Ordinal).Where(k => (before.GetValueOrDefault(k, Absent), now.GetValueOrDefault(k, Absent)) is var (a, b) && a != b && !(b == Absent && scope.IsOwn(k)))];

    // Contents, not times: moving a file, or restoring one with its old time, must count, and touching one must not.
    public static string Of(string path, bool isImmutable)
    {
        try
        {
            // Project files can ask whether a folder exists, too.
            if (!File.Exists(path)) return Directory.Exists(path) ? "folder" : Absent;
            // The attributes of a link are its own, so ask the file behind it.
            var file = new FileInfo(path);
            file = file.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? file;
            if (isImmutable) return $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
            // A named pipe has no length either, and reading one would wait for ever.
            if (file.Length == 0) return Hash([]);
            using var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Name(SHA256.HashData(content));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    public static string Hash(byte[] bytes) => Name(SHA256.HashData(bytes));

    private static string Name(byte[] hash) => Convert.ToHexString(hash.AsSpan(0, 12));
}
