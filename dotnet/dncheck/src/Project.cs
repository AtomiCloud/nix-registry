using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace DnCheck;

internal static class Paths
{
    public static readonly StringComparer Comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    public static bool IsUnder(string path, string folder) => path.Length > folder.Length && path[folder.Length] == Path.DirectorySeparatorChar
        && Comparer.Equals(path[..folder.Length], folder);

    public static string Shown(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}

/// <summary>One compiled project, for one target framework, as the build wrote it down.</summary>
internal sealed class Project
{
    private Project(string id, ILookup<string, string> facts)
    {
        string One(string key) => facts[key].FirstOrDefault() ?? "";
        string? Maybe(string key) => One(key) is { Length: > 0 } value ? Path.GetFullPath(value) : null;
        this.Id = id;
        this.File = One("project");
        this.Folder = Path.GetDirectoryName(this.File)!;
        this.RoslynDir = Path.GetFullPath(One("roslyn"));
        this.Sdk = Path.TrimEndingDirectorySeparator(Path.GetFullPath(One("sdk")));
        this.IsTest = One("test").Equals("true", StringComparison.OrdinalIgnoreCase);
        this.ArgumentsFile = Path.Combine(One("record"), "dncheck.args");
        this.Output = Maybe("output");
        this.Reference = Maybe("reference");
        this.Packages = Maybe("packages");
        this.Own = [.. facts["own"].Select(o => Path.TrimEndingDirectorySeparator(Path.GetFullPath(o)))];
        this.Compiled = facts["compiled"].ToHashSet(Paths.Comparer);
        this.Read = [.. facts["read"]];
    }

    public string Id { get; }

    public string File { get; }

    public string Folder { get; }

    public string Name => Path.GetFileNameWithoutExtension(this.File);

    public string RoslynDir { get; }

    /// <summary>The folder of the SDK that built it. The compiler can come from a package instead.</summary>
    public string Sdk { get; }

    public bool IsTest { get; }

    /// <summary>The exact compiler arguments. Written after a compile that worked, so it doubles as proof of one.</summary>
    public string ArgumentsFile { get; }

    /// <summary>The assembly in the output folder.</summary>
    public string? Output { get; }

    /// <summary>The assembly's public face, which other projects compile against.</summary>
    public string? Reference { get; }

    public string? Packages { get; }

    /// <summary>The folders this project's builds write to.</summary>
    public List<string> Own { get; }

    /// <summary>What the compiler should read, by this build's own evaluation.</summary>
    public HashSet<string> Compiled { get; }

    /// <summary>Other files the build read.</summary>
    public List<string> Read { get; }

    public bool HasRecord => System.IO.File.Exists(this.ArgumentsFile);

    public string[] Arguments => this.arguments ??= System.IO.File.ReadAllLines(this.ArgumentsFile);

    public CSharpCommandLineArguments Parsed => this.parsed ??= CSharpCommandLineParser.Default.Parse(this.Arguments, this.Folder, sdkDirectory: null);

    private string[]? arguments;
    private CSharpCommandLineArguments? parsed;

    public string? LintLog => this.Parsed.ErrorLogOptions?.Path;

    public string Assembly => Path.GetFileName(this.Parsed.OutputFileName ?? this.Name + ".dll");

    public IEnumerable<string> Sources => this.Parsed.SourceFiles.Select(s => this.Full(s.Path));

    public IEnumerable<string> References => this.Parsed.MetadataReferences.Select(r => this.Full(r.Reference));

    public IEnumerable<string> Analyzers => this.Parsed.AnalyzerReferences.Select(a => this.Full(a.FilePath));

    public IEnumerable<string> Settings => this.Parsed.AdditionalFiles.Select(f => this.Full(f.Path)).Concat(this.Parsed.AnalyzerConfigPaths.Select(this.Full));

    /// <summary>Whether the last compile read exactly the files this build would give the compiler.</summary>
    public bool IsCurrent => this.HasRecord && this.Compiled.SetEquals(this.Sources.Concat(this.References).Concat(this.Analyzers).Concat(this.Settings));

    /// <summary>Everything the answer about this project rests on, its own record included.</summary>
    public IEnumerable<string> Inputs => this.Compiled.Concat(this.Read).Append(this.File).Append(this.ArgumentsFile)
        .Concat(new[] { this.LintLog, this.Reference ?? this.Output }.OfType<string>());

    private string Full(string path) => Path.GetFullPath(path, this.Folder);

    /// <summary>The projects of one build. Temporary ones (WPF makes them) are gone by now.</summary>
    public static List<Project> Load(string run) =>
        [.. Directory.EnumerateFiles(run, "*.project")
            .Select(f => new Project(Path.GetFileNameWithoutExtension(f), System.IO.File.ReadLines(f).Select(l => l.Split('=', 2)).Where(l => l.Length == 2).ToLookup(l => l[0], l => l[1])))
            .Where(p => System.IO.File.Exists(p.File))
            .OrderBy(p => p.File, StringComparer.Ordinal).ThenBy(p => p.ArgumentsFile, StringComparer.Ordinal)];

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
