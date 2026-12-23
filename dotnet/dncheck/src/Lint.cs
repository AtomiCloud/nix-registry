using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DnCheck;

/// <summary>Runs the SDK's style rules, down to suggestion level.</summary>
internal static class Lint
{
    public static async Task<List<Finding>> Run(Project project, CSharpCompilation compilation, Severities severities, List<AdditionalText> texts, List<AnalyzerFileReference> references, Func<string, bool> isGenerated)
    {
        var style = Path.Combine(project.Sdk, "Sdks", "Microsoft.NET.Sdk", "codestyle", "cs");
        var rules = new[] { "Microsoft.CodeAnalysis.CodeStyle.dll", "Microsoft.CodeAnalysis.CSharp.CodeStyle.dll" }
            .SelectMany(f => Load(new AnalyzerFileReference(Path.Combine(style, f), Loader.Instance))).ToList();
        if (rules.Count == 0) throw new InvalidOperationException($"there are no style rules in {style}");

        // The other rules only matter when they can stop a build, or silence one of these. The SDK's own silence nothing.
        var options = compilation.Options;
        var canStop = severities.HasErrors || options.GeneralDiagnosticOption == ReportDiagnostic.Error || options.SpecificDiagnosticOptions.ContainsValue(ReportDiagnostic.Error);
        var others = references.Where(r => !Paths.IsUnder(r.FullPath, style) && (canStop || !Paths.IsUnder(r.FullPath, project.Sdk))).SelectMany(r => Load(r)).Where(a => canStop || a is DiagnosticSuppressor);

        var found = await compilation.WithAnalyzers([.. rules, .. others], new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([.. texts], severities.Options), onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false)).GetAnalyzerDiagnosticsAsync();
        if (found.Any(d => IsError(d) && !IsStyle(d))) throw new BrokenCode(found.Where(d => !IsStyle(d)), isSure: true);
        return [.. found.Where(d => d.Severity != DiagnosticSeverity.Hidden && !d.IsSuppressed && (IsStyle(d) ? d.Location.IsInSource && !isGenerated(d.Location.SourceTree!.FilePath) : d.Id == "AD0001"))
            .Select(d => new Finding("lint", d.Id, d.Location.SourceTree?.FilePath ?? project.File, d.Location.GetLineSpan().StartLinePosition.Line + 1, d.GetMessage()))];
    }

    private static bool IsStyle(Diagnostic diagnostic) => diagnostic.Id.StartsWith("IDE", StringComparison.Ordinal);

    private static bool IsError(Diagnostic diagnostic) => diagnostic is { Severity: DiagnosticSeverity.Error, IsSuppressed: false };

    private static ImmutableArray<DiagnosticAnalyzer> Load(AnalyzerFileReference reference)
    {
        AnalyzerLoadFailureEventArgs? failure = null;
        reference.AnalyzerLoadFailed += (_, e) => failure = e.ErrorCode == AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers ? failure : e;
        var analyzers = reference.GetAnalyzers(LanguageNames.CSharp);
        return failure is null ? analyzers : throw new InvalidOperationException($"{reference.FullPath} did not load, so its rules did not run: {failure.Message}");
    }
}
