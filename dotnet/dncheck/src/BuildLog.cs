using Microsoft.Build.Framework;

namespace DnCheck;

/// <summary>Loaded by MSBuild during the build: writes down every project file it read, and every error. MSBuild offers a project no list of its own imports.</summary>
public sealed class BuildLog : ILogger
{
    private readonly HashSet<string> lines = new(StringComparer.Ordinal);

    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Diagnostic;

    /// <summary>The file to write.</summary>
    public string? Parameters { get; set; }

    public void Initialize(IEventSource eventSource)
    {
        eventSource.AnyEventRaised += (_, e) =>
        {
            if (e is ProjectImportedEventArgs { ImportedProjectFile: { } import }) this.lines.Add($"import\t{import}");
            else if (e is BuildErrorEventArgs error) this.lines.Add($"error\t{error.Code}\t{error.File}\t{error.LineNumber}\t{error.Message?.ReplaceLineEndings(" ")}");
        };
    }

    public void Shutdown() => File.WriteAllLines(this.Parameters!, this.lines);
}
