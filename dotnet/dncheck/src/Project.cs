using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DnCheck;

internal static class Paths
{
    private static StringComparer? comparer;

    /// <summary>How names compare where the code lies. The build's own processes start there.</summary>
    public static StringComparer Comparer => comparer ??= For(Environment.CurrentDirectory);

    public static void Use(string root) => comparer = For(root);

    // Macs and Windows have disks and folders of both kinds, so one of the names there is asked for in the other case.
    private static StringComparer For(string folder)
    {
        var names = Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e)!).ToHashSet(StringComparer.Ordinal);
        var other = names.Select(n => string.Concat(n.Select(c => char.IsAsciiLetterUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c)))).FirstOrDefault(n => !names.Contains(n));
        return (other is null ? OperatingSystem.IsLinux() : !Path.Exists(Path.Combine(folder, other))) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
    }

    public static bool IsUnder(string path, string folder) => path.Length > folder.Length && path[folder.Length] == Path.DirectorySeparatorChar
        && Comparer.Equals(path[..folder.Length], folder);

    /// <summary>The same place with every link on the way followed.</summary>
    public static string Real(string path)
    {
        // One link at a time: where a link leads to depends on where it really lies, and .NET goes by how the path is written.
        var real = Path.GetPathRoot(path)!;
        var left = new Stack<string>(Parts(path));
        for (var links = 0; left.TryPop(out var part);)
        {
            if (part is "." or "") continue;
            var here = part == ".." ? Path.GetDirectoryName(real) ?? real : Path.Combine(real, part);
            // As many as the system follows. After that it is a circle.
            if (part == ".." || new FileInfo(here).LinkTarget is not { } target || ++links > 40)
            {
                real = here;
                continue;
            }
            if (Path.IsPathRooted(target)) real = Path.GetPathRoot(Path.GetFullPath(target))!;
            foreach (var next in Parts(target)) left.Push(next);
        }
        return real;

        static IEnumerable<string> Parts(string path) => path[(Path.GetPathRoot(path)?.Length ?? 0)..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Reverse();
    }

    public static string Shown(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}

/// <summary>One compiled project, for one target framework, as the build wrote it down.</summary>
internal sealed class Project
{
    private readonly string run;
    private readonly ILookup<string, string> facts;

    private Project(string run, string id)
    {
        this.run = run;
        this.Id = id;
        this.facts = System.IO.File.ReadLines(Path.Combine(run, id + ".project")).Select(l => l.Split('=', 2)).Where(l => l.Length == 2).ToLookup(l => l[0], l => l[1]);
        this.File = this.One("project");
        this.Folder = Path.GetDirectoryName(this.File)!;
        this.RoslynDir = Path.GetFullPath(this.One("roslyn"));
        this.Sdk = Path.TrimEndingDirectorySeparator(Path.GetFullPath(this.One("sdk")));
        this.IsTest = this.One("test").Equals("true", StringComparison.OrdinalIgnoreCase);
        this.HasDefaults = this.One("defaults") == "true";
        this.Own = [.. this.facts["own"].Select(o => Path.TrimEndingDirectorySeparator(Path.GetFullPath(o)))];
        this.Compiled = this.facts["compiled"].ToHashSet(Paths.Comparer);
        this.Read = [.. this.facts["read"]];
        this.Copied = System.IO.File.Exists(this.CopiesFile) ? [.. System.IO.File.ReadLines(this.CopiesFile).Where(l => l.Length > 0)] : [];
    }

    private string One(string key) => this.facts[key].FirstOrDefault() ?? "";

    private string? Maybe(string key) => this.One(key) is { Length: > 0 } value ? Path.GetFullPath(value) : null;

    public string Id { get; }

    public string File { get; }

    public string Folder { get; }

    public string Name => Path.GetFileNameWithoutExtension(this.File);

    public string RoslynDir { get; }

    /// <summary>The folder of the SDK that built it. The compiler can come from a package instead.</summary>
    public string Sdk { get; }

    public bool IsTest { get; }

    /// <summary>The assembly in the output folder.</summary>
    public string? Output => this.Maybe("output");

    /// <summary>The assembly's public face, which other projects compile against.</summary>
    public string? Reference => this.Maybe("reference");

    /// <summary>The assembly in obj.</summary>
    public string? Built => this.Maybe("built");

    public string? Packages => this.Maybe("packages");

    /// <summary>What NuGet chose.</summary>
    public string? Restored => this.Maybe("restored");

    public string Configuration => this.One("configuration");

    /// <summary>What tells the builds of one project file apart, besides the configuration.</summary>
    public string Framework => this.One("framework");

    public string Language => this.One("language");

    /// <summary>Not built, but known from the Release build.</summary>
    public bool IsDerived => this.Id.EndsWith(Derived, StringComparison.Ordinal);

    private const string Derived = ".debug";

    /// <summary>Writes down what a Debug build would, if nothing but the SDK makes a difference.</summary>
    public static bool AddDebug(List<Project> release)
    {
        const string symbols = "/define:";
        foreach (var project in release)
        {
            if (!project.HasRecord) return false;
            var arguments = System.IO.File.ReadAllLines(project.ArgumentsFile);
            var place = Array.FindLastIndex(arguments, a => a.StartsWith(symbols, StringComparison.Ordinal));
            if (place < 0 || arguments[place][symbols.Length..].Trim('"').Split(';') is var defined && !defined.Contains("RELEASE")) return false;
            arguments[place] = symbols + string.Join(';', defined.Select(d => d == "RELEASE" ? "DEBUG" : d));
            var id = Path.Combine(project.run, project.Id + Derived);
            System.IO.File.WriteAllLines(id + ".args", arguments.Select(a => a == "/optimize+" ? "/optimize-" : a));
            if (System.IO.File.Exists(project.CopiesFile)) System.IO.File.Copy(project.CopiesFile, id + ".copies");
            System.IO.File.WriteAllLines(id + ".project", System.IO.File.ReadLines(Path.Combine(project.run, project.Id + ".project")).Select(l => l == "configuration=Release" ? "configuration=Debug" : l));
        }
        return true;
    }

    /// <summary>The folders this project's builds write to.</summary>
    public List<string> Own { get; }

    /// <summary>What the compiler should read, by this build's own evaluation.</summary>
    public HashSet<string> Compiled { get; }

    /// <summary>Other files the build read.</summary>
    public List<string> Read { get; }

    /// <summary>Files that a build puts beside the assembly. It fails without them.</summary>
    public List<string> Copied { get; }

    private string CopiesFile => Path.Combine(this.run, this.Id + ".copies");

    private bool HasDefaults { get; }

    /// <summary>The exact compiler arguments. Written after a compile that worked, so it doubles as proof of one.</summary>
    public string ArgumentsFile => Path.Combine(this.run, this.Id + ".args");

    public bool HasRecord => System.IO.File.Exists(this.ArgumentsFile);

    public CSharpCommandLineArguments Parsed => this.parsed ??= CSharpCommandLineParser.Default.Parse(System.IO.File.ReadAllLines(this.ArgumentsFile), this.Folder, sdkDirectory: null);

    private CSharpCommandLineArguments? parsed;

    /// <summary>The arguments that name no source file. Analyzers run here whatever the build does with them.</summary>
    public IEnumerable<string> Switches
    {
        get
        {
            var sources = this.Parsed.SourceFiles.Select(s => s.Path).ToHashSet(StringComparer.Ordinal);
            return System.IO.File.ReadLines(this.ArgumentsFile).Where(a => !sources.Contains(Path.GetFullPath(a, this.Folder)) && !a.StartsWith("/skipanalyzers", StringComparison.Ordinal));
        }
    }

    // What these say is no file that the compiler reads. An argument that is not in one of these lists is taken to name one.
    private static readonly HashSet<string> NoFile = new(StringComparer.OrdinalIgnoreCase)
    {
        "define", "d", "nowarn", "warnaserror", "warnaserror+", "warnaserror-", "warn", "w", "langversion", "features", "target", "t", "platform", "nullable", "main", "m",
        "filealign", "codepage", "checksumalgorithm", "debug", "pathmap", "baseaddress", "subsystemversion", "preferreduilang", "moduleassemblyname", "modulename", "runtimemetadataversion",
        "out", "refout", "pdb", "doc", "generatedfilesout", "errorlog", "touchedfiles", "errorreport",
    };

    private static readonly HashSet<string> Elsewhere = new(StringComparer.OrdinalIgnoreCase) { "reference", "r", "link", "l", "analyzer", "a", "analyzerconfig", "additionalfile" };

    /// <summary>
    /// Every other file that an argument may name, there or not: resources, keys, rule sets, icons, response files, and whatever a switch that dncheck does not know may say.
    /// </summary>
    public List<string> Others => this.others ??= [.. this.FindOthers().Distinct(Paths.Comparer).Order(StringComparer.Ordinal)];

    private List<string>? others;

    private IEnumerable<string> FindOthers()
    {
        if (!this.HasRecord) return [];
        var found = new HashSet<string>(Paths.Comparer);
        Arguments(System.IO.File.ReadLines(this.ArgumentsFile));
        return found;

        void Arguments(IEnumerable<string> arguments)
        {
            foreach (var argument in arguments)
            {
                if (argument.StartsWith('@'))
                {
                    var file = this.Full(argument[1..].Trim('"'));
                    if (found.Add(file) && System.IO.File.Exists(file))
                        Arguments(System.IO.File.ReadLines(file).Where(l => !l.TrimStart().StartsWith('#')).SelectMany(l => CommandLineParser.SplitCommandLineIntoArguments(l, removeHashComments: true)));
                }
                if (Regex.Match(argument, @"^[/-]([\w+-]+):(.*)$", RegexOptions.Singleline) is not { Success: true } option || NoFile.Contains(option.Groups[1].Value) || Elsewhere.Contains(option.Groups[1].Value)) continue;
                var value = option.Groups[2].Value;
                foreach (var text in Regex.Matches(value, @"(?:""[^""]*""|[^"",;])+").Select(m => m.Value).Append(value).Select(v => v.Replace("\"", "").Trim()).Where(v => v.Length > 0))
                {
                    if (option.Groups[1].Value.Equals("ruleset", StringComparison.OrdinalIgnoreCase)) Rules(this.Full(text));
                    else found.Add(this.Full(text));
                }
            }
        }

        // One rule set can include others.
        void Rules(string file)
        {
            if (!found.Add(file) || !System.IO.File.Exists(file)) return;
            try
            {
                foreach (var other in XDocument.Load(file).Descendants("Include").Select(i => i.Attribute("Path")?.Value).OfType<string>())
                    Rules(Path.GetFullPath(Environment.ExpandEnvironmentVariables(other).Replace('\\', Path.DirectorySeparatorChar), Path.GetDirectoryName(file)!));
            }
            catch (System.Xml.XmlException)
            {
                // The compiler says so.
            }
        }
    }

    public string Assembly => Path.GetFileName(this.Parsed.OutputFileName ?? this.Name + ".dll");

    /// <summary>By name, so that how a build lists them makes no difference.</summary>
    public IEnumerable<string> Sources => this.Parsed.SourceFiles.Select(s => this.Full(s.Path)).Order(StringComparer.Ordinal);

    public IEnumerable<string> References => this.Parsed.MetadataReferences.Select(r => this.Full(r.Reference));

    public IEnumerable<string> Analyzers => this.Parsed.AnalyzerReferences.Select(a => this.Full(a.FilePath));

    public IEnumerable<string> Settings => this.Parsed.AdditionalFiles.Select(f => this.Full(f.Path)).Concat(this.Parsed.AnalyzerConfigPaths.Select(this.Full));

    /// <summary>Whether the last compile read exactly the files this build would give the compiler.</summary>
    public bool IsCurrent => this.HasRecord && this.Compiled.SetEquals(this.Sources.Concat(this.References).Concat(this.Analyzers).Concat(this.Settings));

    /// <summary>Everything the answer about this project rests on.</summary>
    public IEnumerable<string> Inputs => this.Compiled.Concat(this.Read).Concat(this.Copied).Concat(this.Others).Append(this.File);

    public string Full(string path) => Path.GetFullPath(path, this.Folder);

    // What the build itself wrote is copied, so the answer does not depend on bin and obj staying as they are.
    private static string Copy(string run, string file) => Path.Combine(run, "own", Stamps.Hash(System.Text.Encoding.UTF8.GetBytes(file)) + Path.GetExtension(file));

    public string? CopyOf(string file) => System.IO.File.Exists(Copy(this.run, file)) ? Copy(this.run, file) : null;

    public void CopyOwn(Scope scope, HashSet<string> ours)
    {
        Directory.CreateDirectory(Path.Combine(this.run, "own"));
        foreach (var file in this.Sources.Concat(this.Settings).Concat(this.Others).Concat(this.References.Where(r => !ours.Contains(r))).Where(f => scope.IsOwn(f) && System.IO.File.Exists(f))) System.IO.File.Copy(file, Copy(this.run, file), overwrite: true);
    }

    /// <summary>Whether the SDK's own pattern alone decides if this C# file belongs to the project.</summary>
    public bool IsPlain(string file, Scope scope)
    {
        if (!this.HasDefaults) return false;
        for (var folder = Path.GetDirectoryName(file); folder is not null && folder.Length >= this.Folder.Length; folder = Path.GetDirectoryName(folder))
        {
            if (Stamps.Inherited.Select(n => Path.Combine(folder, n)).Any(f => System.IO.File.Exists(f) && !this.Compiled.Contains(f) && !scope.Imports.Contains(f))) return false;
        }
        return true;
    }

    /// <summary>Whether a build would compile this file, if it is there.</summary>
    public bool Takes(string file) => Paths.IsUnder(file, this.Folder) && !Globs.Matches(this.One("excludes"), this.Folder, file);

    /// <summary>The same projects, with files that came or went. In a new folder, because the old one belongs to the last answer.</summary>
    public static void Rewrite(List<Project> projects, string run, List<string> changes)
    {
        Directory.CreateDirectory(Path.Combine(run, "own"));
        foreach (var file in Directory.EnumerateFiles(projects[0].run, "*", SearchOption.AllDirectories)) System.IO.File.Copy(file, Path.Combine(run, Path.GetRelativePath(projects[0].run, file)));
        // One that some project had before has only changed.
        var known = projects.SelectMany(p => p.Sources.Concat(p.Settings)).ToHashSet(Paths.Comparer);
        foreach (var project in projects)
        {
            var sources = project.Sources.ToHashSet(Paths.Comparer);
            var gone = changes.Where(c => sources.Contains(c) && !System.IO.File.Exists(c)).ToHashSet(Paths.Comparer);
            var come = changes.Where(c => !known.Contains(c) && System.IO.File.Exists(c) && project.Takes(c)).ToList();
            if (gone.Count + come.Count == 0) continue;
            System.IO.File.WriteAllLines(Path.Combine(run, project.Id + ".args"), System.IO.File.ReadLines(project.ArgumentsFile).Where(a => !gone.Contains(project.Full(a))).Concat(come.Select(c => Path.GetRelativePath(project.Folder, c))));
            System.IO.File.WriteAllLines(Path.Combine(run, project.Id + ".project"), System.IO.File.ReadLines(Path.Combine(project.run, project.Id + ".project"))
                .Where(l => !l.StartsWith("compiled=", StringComparison.Ordinal) || !gone.Contains(l["compiled=".Length..])).Concat(come.Select(c => $"compiled={c}")));
        }
    }

    /// <summary>The projects of one build. Temporary ones (WPF makes them) are gone by now.</summary>
    public static List<Project> Load(string run) =>
        [.. Directory.EnumerateFiles(run, "*.project").Select(f => new Project(run, Path.GetFileNameWithoutExtension(f)))
            .Where(p => System.IO.File.Exists(p.File))
            .OrderBy(p => p.File, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal)];

    /// <summary>The C# projects the solution names, wherever they are.</summary>
    public static List<string> Named(string solution)
    {
        var folder = Path.GetDirectoryName(solution)!;
        IEnumerable<string> found = Path.GetExtension(solution).ToLowerInvariant() switch
        {
            ".slnx" => XDocument.Load(solution).Descendants("Project").Select(p => p.Attribute("Path")?.Value).OfType<string>(),
            ".sln" => Regex.Matches(System.IO.File.ReadAllText(solution), """^Project\("[^"]*"\)\s*=\s*"[^"]*",\s*"([^"]*)""", RegexOptions.Multiline).Select(m => m.Groups[1].Value),
            ".slnf" => Filtered(),
            _ => [solution],
        };
        return [.. found.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(p => Path.GetFullPath(p.Replace('\\', Path.DirectorySeparatorChar), folder))];

        // A filter's paths start at the solution it filters.
        IEnumerable<string> Filtered()
        {
            using var filter = JsonDocument.Parse(System.IO.File.ReadAllBytes(solution));
            var inner = filter.RootElement.GetProperty("solution");
            folder = Path.GetDirectoryName(Path.GetFullPath(inner.GetProperty("path").GetString()!.Replace('\\', Path.DirectorySeparatorChar), folder))!;
            return [.. inner.GetProperty("projects").EnumerateArray().Select(p => p.GetString()!)];
        }
    }
}
