using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DnCheck;

/// <summary>What the repository's .editorconfig and .globalconfig files say, and below them the style rules that `dotnet format` enforces by default.</summary>
internal sealed class Severities : SyntaxTreeOptionsProvider
{
    // `dotnet format style --severity info` applies these. The compiler only runs a style rule that something names.
    private const string Defaults =
        "IDE0016 IDE0017 IDE0018 IDE0019 IDE0020 IDE0023 IDE0024 IDE0025 IDE0026 IDE0027 IDE0028 IDE0029 IDE0030 IDE0031 IDE0033 IDE0034 IDE0035 IDE0036 IDE0037 IDE0039 " +
        "IDE0041 IDE0042 IDE0043 IDE0044 IDE0051 IDE0053 IDE0054 IDE0056 IDE0057 IDE0059 IDE0060 IDE0062 IDE0063 IDE0064 IDE0065 IDE0066 IDE0070 IDE0071 IDE0073 IDE0074 " +
        "IDE0075 IDE0076 IDE0077 IDE0080 IDE0082 IDE0083 IDE0090 IDE0100 IDE0110 IDE0121 IDE0130 IDE0150 IDE0161 IDE0170 IDE0180 IDE0210 IDE0211 IDE0220 IDE0221 IDE0230 " +
        "IDE0240 IDE0241 IDE0250 IDE0251 IDE0260 IDE0270 IDE0280 IDE0290 IDE0300 IDE0301 IDE0302 IDE0303 IDE0304 IDE0305 IDE0306 IDE0320 IDE0330 IDE0340 IDE0350 IDE0360 " +
        "IDE0380 IDE0390 IDE0391 IDE1005 IDE1006";

    private static readonly HashSet<string> ByDefault = [.. Defaults.Split(' ')];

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

    public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
    {
        var file = this.Of(tree.FilePath);
        if (file.TreeOptions.TryGetValue(diagnosticId, out severity)) return true;
        if (this.configs.GlobalConfigOptions.TreeOptions.ContainsKey(diagnosticId) || !ByDefault.Contains(diagnosticId)) return false;
        // A severity for all style rules at once is the repository's own choice too.
        if (file.AnalyzerOptions.ContainsKey("dotnet_analyzer_diagnostic.category-style.severity") || file.AnalyzerOptions.ContainsKey("dotnet_analyzer_diagnostic.severity")) return false;
        severity = ReportDiagnostic.Info;
        return true;
    }

    public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity) =>
        this.configs.GlobalConfigOptions.TreeOptions.TryGetValue(diagnosticId, out severity);

    private const string All = "dotnet_analyzer_diagnostic";

    /// <summary>Whether some file may give this rule this severity.</summary>
    public bool MayBe(string rule, string severity) => this.set[rule].Concat(this.set[All]).Contains(severity);

    // An option can give its rule a severity too, as in `option = true:warning`. These belong to rules that are on anyway.
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "dotnet_style_object_initializer", "dotnet_style_collection_initializer", "dotnet_style_explicit_tuple_names", "dotnet_style_null_propagation", "dotnet_style_coalesce_expression",
        "dotnet_style_prefer_inferred_tuple_names", "dotnet_style_prefer_inferred_anonymous_type_member_names", "csharp_style_pattern_matching_over_is_with_cast_check",
        "csharp_style_pattern_matching_over_as_with_null_check", "csharp_style_throw_expression", "csharp_style_conditional_delegate_call", "csharp_preferred_modifier_order",
        "csharp_style_deconstructed_variable_declaration", "csharp_prefer_simple_default_expression", "csharp_style_prefer_local_over_anonymous_function", "csharp_style_inlined_variable_declaration",
    };

    // The slowest rules that are off by default, and the options that can turn them on.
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
        && rules.TrueForAll(id => !ByDefault.Contains(id) && !options.SpecificDiagnosticOptions.ContainsKey(id) && !this.set.Contains(id) && !this.set.Contains(All)
            && (Slow.TryGetValue(id, out var others) ? !others.Any(this.set.Contains) : this.set.All(s => !s.Key.Contains('_') || Known.Contains(s.Key))))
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
