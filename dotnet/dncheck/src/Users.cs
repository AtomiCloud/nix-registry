using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Net;
using System.Text.RegularExpressions;

namespace DnCheck;

/// <summary>
/// With a solution filter: who else uses the code of these projects. What a project outside the filter uses cannot be seen, so there only private code can be called unused.
/// Those projects are not built, so this goes by the text of their files, whatever condition stands there. When the text does not say what a project uses, there is no answer.
/// </summary>
internal sealed class Users
{
    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.Singleline;

    // Where MSBuild, the SDK and packages lie. They know nothing of a project in this repository.
    private static readonly Regex NotOurs = new(@"^\$\((MSBuildExtensionsPath|MSBuildExtensionsPath32|MSBuildExtensionsPath64|MSBuildToolsPath|MSBuildBinPath|MSBuildSDKsPath|VSToolsPath|NuGetPackageRoot|Pkg\w+)\)", Loose);

    // `$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))`, and nothing else of that kind.
    private static readonly Regex FileAbove = new(@"^\$\(\[MSBuild\]::GetPathOfFileAbove\(\s*['""`]?([\w.-]+)['""`]?\s*(,\s*['""`]?\$\((MSBuildThisFileDirectory|MSBuildProjectDirectory)\)[./\\]*['""`]?\s*)?\)\)$", Loose);

    private static readonly string[] Always = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    private readonly ConcurrentDictionary<string, Lazy<(List<string> Compiled, List<string> Imported)?>> texts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> names = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> sources = new(StringComparer.Ordinal);
    private volatile string? unclear;

    /// <summary>What cannot be judged as if this were all.</summary>
    /// <param name="Unnamed">Projects that are only built because another one needs them, and maybe not for all their target frameworks.</param>
    /// <param name="Projects">Those that somebody outside uses.</param>
    /// <param name="Linked">Files that are also the code of a project outside.</param>
    /// <param name="Used">The files of Projects.</param>
    /// <param name="Skipped">The files of Unnamed, and Linked.</param>
    /// <param name="Unclear">What dncheck does not understand. Then the rest says nothing.</param>
    internal sealed record Answer(List<string> Unnamed, List<string> Projects, List<string> Linked, HashSet<string> Used, HashSet<string> Skipped, string? Unclear);

    /// <summary>For a whole solution.</summary>
    public static Answer Nobody { get; } = new([], [], [], [], [], null);

    /// <param name="named">The projects that the filter names. All others are outside, also when they are built.</param>
    public static Answer Of(HashSet<string> named, List<string> solution, List<(ILookup<string, string> Of, Sheet Sheet)> inside)
    {
        var unnamed = inside.Select(p => p.Of["project"].First()).Where(p => !named.Contains(p)).Distinct().Order(StringComparer.Ordinal).ToList();
        var users = new Users();
        Parallel.ForEach(solution.Where(p => !named.Contains(p)).Union(unnamed), users.Read);
        var used = new HashSet<string>(StringComparer.Ordinal);
        if (users.unclear is not null) return Nobody with { Unclear = users.unclear };

        var refers = inside.ToLookup(p => p.Of["project"].First(), p => p.Of["refers"], StringComparer.Ordinal);
        var next = new Stack<string>(inside.Where(p => users.names.ContainsKey(Path.GetFileName(p.Of["project"].First())) || users.names.ContainsKey(p.Of["output"].First().Split('|')[^1])).Select(p => p.Of["project"].First()));
        // Who uses a project can also use what that one refers to.
        while (next.TryPop(out var project))
        {
            if (!refers.Contains(project) || !used.Add(project)) continue;
            foreach (var one in refers[project].SelectMany(r => r)) next.Push(one);
        }
        var sources = users.sources.Keys.ToList();
        bool IsLinked(string file) => sources.Exists(s => s.EndsWith('/') ? file.StartsWith(s, StringComparison.Ordinal) : s == file || FileSystemName.MatchesSimpleExpression(s, Path.GetFileName(file)));
        HashSet<string> Files(Func<string, string, bool> which) => inside.SelectMany(p => p.Sheet.Read.Select(r => r.Path).Where(f => which(p.Of["project"].First(), f))).ToHashSet(StringComparer.Ordinal);
        var linked = sources.Count == 0 ? [] : Files((project, file) => named.Contains(project) && IsLinked(file.Replace('\\', '/')));
        return new Answer(unnamed, [.. used.Where(named.Contains).Order(StringComparer.Ordinal)], [.. linked.Order(StringComparer.Ordinal)], Files((project, _) => used.Contains(project)), [.. linked, .. Files((project, _) => !named.Contains(project))], null);
    }

    private void Read(string project)
    {
        var folder = Path.GetDirectoryName(project)!;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var next = new Stack<string>([project, project + ".user", .. Always.SelectMany(name => Above(folder, name))]);
        while (next.TryPop(out var file))
        {
            // Many projects have the same files above them.
            if (!seen.Add(file) || this.texts.GetOrAdd(file, f => new(() => this.Load(f))).Value is not var (compiled, imported)) continue;
            foreach (var one in compiled) this.Source(one, file, folder);
            foreach (var one in imported)
            {
                if (FileAbove.Match(one) is { Success: true } name) foreach (var above in Above(folder, name.Groups[1].Value).Concat(Above(Path.GetDirectoryName(file)!, name.Groups[1].Value))) next.Push(above);
                else if (Resolve(one, file, folder, Path.GetDirectoryName(file)!) is var path && path.IndexOfAny(['$', '@', '%', '*', '?']) < 0) next.Push(path);
                else if (!NotOurs.IsMatch(one)) this.unclear ??= $"{file} imports {one}";
            }
        }
    }

    private (List<string>, List<string>)? Load(string file)
    {
        if (!File.Exists(file)) return null;
        var text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", "", RegexOptions.Singleline);
        // Wherever it stands: as a reference, as a file, or in a property.
        foreach (Match name in Regex.Matches(WebUtility.HtmlDecode(text), @"[^\\/""';<>|\s=]+\.(\w*proj|dll)\b", Loose)) this.names.TryAdd(name.Value, true);
        if (Regex.IsMatch(text, @"DirectoryBuild(Props|Targets)Path|Custom(Before|After)\w+>", Loose)) this.unclear ??= $"{file} brings in files in a way that dncheck does not follow";
        var assemblies = Values(text, "Reference", "Include").ToList();
        foreach (var one in assemblies) this.names.TryAdd(one.Split(',')[0].Trim() + ".dll", true);
        foreach (var one in Values(text, "ProjectReference", "Include").Concat(assemblies).Concat(Regex.Matches(text, "<HintPath>([^<]*)<", Loose).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim())))
        {
            this.names.TryAdd(Name(one), true);
            if (Name(one).IndexOfAny(['$', '@', '%', '*', '?', ')']) >= 0) this.unclear ??= $"{file} refers to {one}";
        }
        return (Values(text, "Compile", "Include").ToList(), Values(text, "Import", "Project").ToList());
    }

    // A file that two projects share is the code of both.
    private void Source(string one, string file, string folder)
    {
        var path = Resolve(one, file, folder, folder).Replace('\\', '/');
        var name = Name(path);
        var star = path.IndexOfAny(['*', '?']);
        if (path.IndexOfAny(['$', '@', '%']) < 0) this.sources.TryAdd(star < 0 ? path : path[..(path.LastIndexOf('/', star) + 1)], true);
        else if (name.IndexOfAny(['$', '@', '%', ')']) < 0 && !name.StartsWith('*')) this.sources.TryAdd(name, true);
        else this.unclear ??= $"{file} compiles {one}";
    }

    private static string Name(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    private static string Resolve(string value, string file, string folder, string from)
    {
        var path = value.Replace("$(MSBuildThisFileDirectory)", Path.GetDirectoryName(file) + "/", StringComparison.OrdinalIgnoreCase).Replace("$(MSBuildProjectDirectory)", folder, StringComparison.OrdinalIgnoreCase).Replace('\\', Path.DirectorySeparatorChar);
        return path.Contains("$(", StringComparison.Ordinal) ? path : Path.GetFullPath(path, from);
    }

    // A condition can hold a `>`.
    private static IEnumerable<string> Values(string text, string element, string attribute) =>
        Regex.Matches(text, $@"<{element}\s(?:[^>""']|""[^""]*""|'[^']*')*?\b{attribute}\s*=\s*(?:""([^""]*)""|'([^']*)')", Loose).SelectMany(m => WebUtility.HtmlDecode(m.Groups[1].Value + m.Groups[2].Value).Split(';')).Select(v => v.Trim()).Where(v => v.Length > 0);

    private static IEnumerable<string> Above(string folder, string name)
    {
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at)) yield return Path.Combine(at, name);
    }
}
