using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DnCheck;

/// <summary>Runs the SDK's style rules, down to suggestion level.</summary>
internal static class Lint
{
    /// <summary>The rules that can have a say. The others only matter when they can stop a build, or silence one of these.</summary>
    public static ImmutableArray<DiagnosticAnalyzer> Rules(Project project, Severities severities, List<AnalyzerFileReference> references)
    {
        var options = project.Parsed.CompilationOptions;
        var style = Path.Combine(project.Sdk, "Sdks", "Microsoft.NET.Sdk", "codestyle", "cs");
        var rules = new[] { "Microsoft.CodeAnalysis.CodeStyle.dll", "Microsoft.CodeAnalysis.CSharp.CodeStyle.dll" }
            .SelectMany(f => Load(new AnalyzerFileReference(Path.Combine(style, f), Loader.Instance))).Where(a => !severities.IsSilent(a, options)).ToList();
        if (rules.Count == 0) throw new InvalidOperationException($"there are no style rules in {style}");

        bool CanStop(DiagnosticDescriptor rule) => rule.DefaultSeverity == DiagnosticSeverity.Error
            || (options.GeneralDiagnosticOption == ReportDiagnostic.Error && (rule.DefaultSeverity == DiagnosticSeverity.Warning || severities.MayBe(rule.Id, "warning") || options.SpecificDiagnosticOptions.GetValueOrDefault(rule.Id) == ReportDiagnostic.Warn))
            || options.SpecificDiagnosticOptions.GetValueOrDefault(rule.Id) == ReportDiagnostic.Error || severities.MayBe(rule.Id, "error");
        // What the SDK brings to silence rules silences none of these.
        return [.. rules, .. references.Where(r => !Paths.IsUnder(r.FullPath, style)).SelectMany(r => Load(r).Where(a => a is DiagnosticSuppressor ? !Paths.IsUnder(r.FullPath, project.Sdk) : a.SupportedDiagnostics.Any(CanStop)))];
    }

    public static async Task<List<Finding>> Run(Project project, CSharpCompilation compilation, ImmutableArray<DiagnosticAnalyzer> rules, Severities severities, List<AdditionalText> texts, Func<string, bool> isGenerated)
    {
        var found = await compilation.WithAnalyzers(rules, new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([.. texts], severities.Options), onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false)).GetAnalyzerDiagnosticsAsync();
        if (found.Any(d => IsError(d) && !IsStyle(d))) throw new BrokenCode(found.Where(d => !IsStyle(d)), isSure: true);
        return [.. found.Where(d => d.Severity != DiagnosticSeverity.Hidden && !d.IsSuppressed && (IsStyle(d) ? d.Location.IsInSource && !isGenerated(d.Location.SourceTree!.FilePath) : d.Id == "AD0001"))
            .Select(d => new Finding("lint", d.Id, d.Location.SourceTree?.FilePath ?? project.File, d.Location.GetLineSpan().StartLinePosition.Line + 1, d.GetMessage()))];
    }

    /// <summary>What is left of the compiler's words after the packages that know better, such as EF Core about a DbSet that nobody sets. The compiler asks them itself in a build.</summary>
    public static async Task<ImmutableArray<Diagnostic>> Unsuppressed(CSharpCompilation compilation, ImmutableArray<Diagnostic> found, List<AnalyzerFileReference> references, Severities severities, List<AdditionalText> texts)
    {
        var said = found.Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.IsSuppressed).Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        if (said.Count == 0) return found;
        var suppressors = references.SelectMany(r => Load(r)).OfType<DiagnosticSuppressor>().Where(s => s.SupportedSuppressions.Any(r => said.Contains(r.SuppressedDiagnosticId))).ToList();
        if (suppressors.Count == 0) return found;
        var open = suppressors.SelectMany(s => s.SupportedSuppressions).Select(s => s.SuppressedDiagnosticId).ToHashSet(StringComparer.Ordinal);
        var left = (await compilation.WithAnalyzers([.. suppressors], new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([.. texts], severities.Options), onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false)).GetAllDiagnosticsAsync())
            .Where(d => !d.IsSuppressed).Select(d => (d.Id, d.Location)).ToHashSet();
        return [.. found.Where(d => !open.Contains(d.Id) || left.Contains((d.Id, d.Location)))];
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
