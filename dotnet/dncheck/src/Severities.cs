using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DnCheck;

/// <summary>What the repository's .editorconfig and .globalconfig files say. Where they say nothing, the SDK's own rules know how severe they are, as in `dotnet format`.</summary>
internal sealed class Severities : SyntaxTreeOptionsProvider
{
    private readonly AnalyzerConfigSet configs;

    // Every rule, option and "all rules" that some file gives a visible severity.
    private readonly ILookup<string, string> set;
    private readonly ConcurrentDictionary<string, AnalyzerConfigOptionsResult> files = new(StringComparer.Ordinal);

    public Severities(List<(string Path, SourceText Text)> configs)
    {
        this.configs = AnalyzerConfigSet.Create(configs.Select(c => AnalyzerConfig.Parse(c.Text, c.Path)).ToList());
        this.set = configs.SelectMany(c => Regex.Matches(c.Text.ToString(), @"^\s*(?:dotnet_diagnostic\.(\S+)\.severity|(dotnet_analyzer_diagnostic)\S*)\s*[=:]\s*(\w+)|^\s*(\w+)\s*[=:][^#;\r\n]*:\s*(\w+)", RegexOptions.IgnoreCase | RegexOptions.Multiline))
            .Select(m => (Name: m.Groups[1].Value + m.Groups[2].Value + m.Groups[4].Value, Severity: (m.Groups[3].Value + m.Groups[5].Value).ToLowerInvariant()))
            .Where(s => s.Severity is not ("none" or "silent" or "hidden")).ToLookup(s => s.Name, s => s.Severity, StringComparer.OrdinalIgnoreCase);
        this.Options = new Provider(this);
    }

    public AnalyzerConfigOptionsProvider Options { get; }

    private AnalyzerConfigOptionsResult Of(string path) => this.files.GetOrAdd(path, this.configs.GetOptionsForSourcePath);

    public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
        !this.Of(tree.FilePath).AnalyzerOptions.TryGetValue("generated_code", out var value) || !bool.TryParse(value, out var generated) ? GeneratedKind.Unknown
        : generated ? GeneratedKind.MarkedGenerated : GeneratedKind.NotGenerated;

    /// <summary>Whether style rules leave this file out: `generated_code` in .editorconfig decides, else its name or first comment, as in the compiler.</summary>
    public bool IsLeftOut(SyntaxTree tree) => this.IsGenerated(tree, CancellationToken.None) switch
    {
        GeneratedKind.MarkedGenerated => true,
        GeneratedKind.NotGenerated => false,
        _ => GeneratedName.IsMatch(Path.GetFileName(tree.FilePath)) || tree.GetRoot().GetLeadingTrivia().Any(t => t.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia && GeneratedComment.IsMatch(t.ToString())),
    };

    private static readonly Regex GeneratedName = new(@"^TemporaryGeneratedFile_|\.(designer|generated|g|g\.i)\.[^.]*$", RegexOptions.IgnoreCase);

    private static readonly Regex GeneratedComment = new("<auto-?generated");

    public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity) =>
        this.Of(tree.FilePath).TreeOptions.TryGetValue(diagnosticId, out severity);

    public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity) =>
        this.configs.GlobalConfigOptions.TreeOptions.TryGetValue(diagnosticId, out severity);

    private const string All = "dotnet_analyzer_diagnostic";

    /// <summary>Whether some file may give this rule this severity.</summary>
    public bool MayBe(string rule, string severity) => this.set[rule].Concat(this.set[All]).Contains(severity);

    // The slowest rules that are off by default, and the options that can turn them on, as in `option = true:warning`.
    private static readonly Dictionary<string, string[]> Slow = new(StringComparer.Ordinal)
    {
        ["IDE0004"] = [],
        ["IDE0005"] = [],
        ["IDE0007"] = ["csharp_style_var_for_built_in_types", "csharp_style_var_when_type_is_apparent", "csharp_style_var_elsewhere"],
        ["IDE0008"] = ["csharp_style_var_for_built_in_types", "csharp_style_var_when_type_is_apparent", "csharp_style_var_elsewhere"],
        ["IDE0032"] = ["dotnet_style_prefer_auto_properties"],
        ["IDE0055"] = [],
        ["IDE0370"] = [],
    };

    /// <summary>Whether everything this style analyzer could say would be hidden.</summary>
    public bool IsSilent(DiagnosticAnalyzer analyzer, CompilationOptions options) =>
        analyzer.SupportedDiagnostics.Select(d => d.Id.Split('_')[0]).Where(id => id.StartsWith("IDE", StringComparison.Ordinal)).Distinct().ToList() is { Count: > 0 } rules
        && rules.TrueForAll(id => Slow.TryGetValue(id, out var others) && !options.SpecificDiagnosticOptions.ContainsKey(id) && !this.set.Contains(id) && !this.set.Contains(All) && !others.Any(this.set.Contains))
        && analyzer.SupportedDiagnostics.All(d => d.DefaultSeverity == DiagnosticSeverity.Hidden || d.Id == "EnableGenerateDocumentationFile");

    private sealed class Provider(Severities owner) : AnalyzerConfigOptionsProvider
    {
        private readonly ConcurrentDictionary<string, Values> files = new(StringComparer.Ordinal);

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values(owner.configs.GlobalConfigOptions.AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => this.Of(tree.FilePath);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => this.Of(textFile.Path);

        private Values Of(string path) => this.files.GetOrAdd(path, p => new Values(owner.Of(p).AnalyzerOptions));
    }

    private sealed class Values(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override IEnumerable<string> Keys => values.Keys;

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
    }
}
