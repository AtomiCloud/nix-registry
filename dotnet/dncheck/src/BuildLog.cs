using System.Collections;
using System.Text.RegularExpressions;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;

namespace DnCheck;

/// <summary>
/// Loaded by MSBuild during the build: writes down what MSBuild offers no project a list of. Every project file it read,
/// and where this repository's own project files look for more files.
/// </summary>
public sealed class BuildLog : ILogger
{
    /// <summary>The environment variable that names a file to hold for as long as the build runs. A build can outlive the dncheck that started it.</summary>
    public const string Busy = "DNCHECK_BUSY";

    /// <summary>The environment variable that names the run this build is for, and the ending of the file that says whose turn it is.</summary>
    public const string ForTurn = "DNCHECK_TURN", Turn = ".turn";

    private readonly HashSet<string> lines = new(StringComparer.Ordinal);
    private readonly Dictionary<int, HashSet<string>> imports = [];
    private readonly Dictionary<string, List<(string Text, Globs.Look Kind)>> looks = [];
    private FileStream? busy;
    private bool isRestored;

    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Diagnostic;

    /// <summary>The file to write.</summary>
    public string? Parameters { get; set; }

    public void Initialize(IEventSource eventSource)
    {
        if (Environment.GetEnvironmentVariable(Busy) is { } file)
        {
            this.busy = Hold(file);
            // The dncheck that started this one was killed before it came this far, and another works in the same folder now.
            if (File.ReadAllText(file + Turn) != Environment.GetEnvironmentVariable(ForTurn)) throw new LoggerException("another dncheck has taken over");
        }
        (eventSource as IEventSource4)?.IncludeEvaluationPropertiesAndItems();
        eventSource.AnyEventRaised += (_, e) =>
        {
            switch (e)
            {
                case ProjectImportedEventArgs { ImportedProjectFile: { } import }:
                    this.lines.Add($"import\t{import}");
                    if (e.BuildEventContext is { } context) this.ImportsOf(context.EvaluationId).Add(import);
                    break;
                case ProjectEvaluationFinishedEventArgs { ProjectFile: { } project, Properties: { } properties } evaluation:
                    this.lines.Add($"evaluated\t{project}");
                    this.Look(project, this.ImportsOf(evaluation.BuildEventContext?.EvaluationId ?? -1), properties);
                    break;
                // The first one. Whatever comes later belongs to the build.
                case TargetFinishedEventArgs { TargetName: "Restore" } when !this.isRestored:
                    this.isRestored = true;
                    this.lines.Add($"restored\t{e.Timestamp.ToUniversalTime().Ticks}");
                    break;
                default: break;
            }
        };
    }

    public void Shutdown()
    {
        File.WriteAllLines(this.Parameters!, this.lines);
        this.busy?.Dispose();
    }

    // Such a build that is no longer wanted can have it for a moment.
    private static FileStream Hold(string file)
    {
        for (var left = 600; ; left--)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (left > 0)
            {
                Thread.Sleep(50);
            }
        }
    }

    private HashSet<string> ImportsOf(int evaluation) => this.imports.TryGetValue(evaluation, out var files) ? files : this.imports[evaluation] = [];

    private void Look(string project, HashSet<string> files, IEnumerable properties)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            // Which one depends on the process that evaluated the project.
            if (property is DictionaryEntry { Key: string key } entry) values[key] = entry.Value as string ?? "";
            else if (property is ProjectPropertyInstance instance) values[instance.Name] = instance.EvaluatedValue;
        }
        var folder = Path.GetDirectoryName(project)!;
        // What a package or the SDK looks for lies in itself or in the project folder.
        var sdk = Path.GetDirectoryName(typeof(ILogger).Assembly.Location)!;
        // A project that restores nothing does not know where packages are, and can have come out of one.
        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetEnvironmentVariable("DOTNET_CLI_HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var outside = new[] { values.GetValueOrDefault("NuGetPackageRoot"), packages, Path.GetDirectoryName(Path.GetDirectoryName(sdk)) }
            .Where(f => !string.IsNullOrEmpty(f)).Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f!))).ToList();
        foreach (var file in files.Append(project).Where(f => !outside.Any(o => Paths.IsUnder(f, o)) && !Path.GetFileName(f).Contains(".nuget.g.", StringComparison.Ordinal)))
        {
            if (!this.looks.TryGetValue(file, out var found)) this.looks[file] = found = Globs.Looks(file);
            foreach (var (text, kind) in found)
            {
                var isPattern = kind == Globs.Look.Pattern;
                var isUnclear = false;
                var path = Regex.Replace(text, @"\$\((\w+)\)", m =>
                {
                    if (m.Groups[1].Value.Equals("MSBuildThisFileDirectory", StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(file) + "/";
                    isUnclear |= !values.TryGetValue(m.Groups[1].Value, out var value);
                    return value ?? "";
                });
                if (kind == Globs.Look.Content)
                {
                    var isKnown = !isUnclear && path.Length > 0 && !Regex.IsMatch(path, @"[$@%]\(");
                    this.lines.Add(isKnown ? $"content\t{Path.GetFullPath(path.Trim().Replace('\\', '/'), folder)}" : $"step\t{Path.GetFileName(file)}\t{text}");
                    continue;
                }
                foreach (var one in path.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(p => !isPattern || Globs.IsPattern(p)))
                {
                    // What an item says about itself can be anything, so everything below the folder before it counts.
                    if (!isUnclear && Regex.Match(one, @"^([^$@%]*[/\\])[^$@/\\]*%\([\w.]+\)[^$@]*$") is { Success: true } known) this.Watch(Path.GetFullPath(known.Groups[1].Value.Replace('\\', '/') + "**/*", folder));
                    else if (isUnclear || Regex.IsMatch(one, @"[$@%]\(")) this.lines.Add($"unclear\t{Path.GetFileName(file)}\t{text}");
                    else if (isPattern) this.Watch(Path.GetFullPath(one.Replace('\\', '/'), folder));
                    else this.lines.Add($"probe\t{Path.GetFullPath(one.Replace('\\', '/'), folder)}");
                }
            }
        }
    }

    // The part before the first folder with a wildcard is where new files can appear.
    private void Watch(string pattern)
    {
        var folder = pattern;
        while (Globs.IsPattern(folder)) folder = Path.GetDirectoryName(folder)!;
        this.lines.Add($"watch\t{folder}\t{(Path.GetDirectoryName(pattern) == folder ? "flat" : "deep")}\t{pattern}");
    }
}
