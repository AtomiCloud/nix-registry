using System.Collections.Immutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DnCheck;

/// <summary>
/// Runs inside the compiler of the real build and says nothing there. It writes down what the project declares, what it uses, and what the SDK's style rules find.
/// MSBuild moves that file into place only after a compile that passed: see DnCheckKeep in dncheck.targets.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class Facts : DiagnosticAnalyzer
{
    // "Not configurable": no setting of the repository can turn it off, and the compiler does not skip it for being silent.
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [new("DNCHECK", "Facts", "Facts", "DnCheck", DiagnosticSeverity.Hidden, isEnabledByDefault: true, customTags: WellKnownDiagnosticTags.NotConfigurable)];

    /// <summary>What comes behind the name of the facts when there are none, because dncheck itself failed.</summary>
    public const string Failed = ".failed";

    /// <summary>The compiler loads each analyzer into a place of its own.</summary>
    internal static AssemblyLoadContext Own { get; } = AssemblyLoadContext.GetLoadContext(typeof(Facts).Assembly)!;

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            if (!start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("dncheck_given", out var place)) return;
            var about = About.Load(File.ReadLines(Encoding.UTF8.GetString(Convert.FromBase64String(place))));
            var sheet = Task.Run(() => Make((CSharpCompilation)start.Compilation, start.Options, about, start.CancellationToken), start.CancellationToken);
            File.Delete(about.Facts + Failed);
            start.RegisterCompilationEndAction(_ =>
            {
                try
                {
                    sheet.GetAwaiter().GetResult().Save(about.Facts + ".new");
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Of what an analyzer throws, the compiler only prints the message.
                    File.WriteAllText(about.Facts + Failed, $"{(e as AggregateException)?.Flatten().InnerException ?? e}");
                    throw;
                }
            });
        });
    }

    /// <summary>Where the part of the compiler lies that sorts `using` lines. The compiler does not bring it, the SDK's `dotnet format` does.</summary>
    internal static string? Format => format;

    private static string? format;

    private static void UseFormat(string folder)
    {
        if (Interlocked.CompareExchange(ref format, folder, null) is null) Own.Resolving += (context, name) => File.Exists(Path.Combine(folder, name.Name + ".dll")) ? context.LoadFromAssemblyPath(Path.Combine(folder, name.Name + ".dll")) : null;
    }

    private static async Task<Sheet> Make(CSharpCompilation built, AnalyzerOptions options, About about, CancellationToken stop)
    {
        var settings = new Settings(options.AnalyzerConfigOptionsProvider, built.Options.SyntaxTreeOptionsProvider);
        // The style rules look into doc comments, also where the build does not ask for a doc file.
        var compilation = built.RemoveAllSyntaxTrees().AddSyntaxTrees(built.SyntaxTrees.Select(settings.WithDocs)).WithOptions(built.Options.WithSyntaxTreeOptionsProvider(settings));
        UseFormat(about.Format);
        var walk = new Walk(about);
        var found = await compilation.WithAnalyzers([.. StyleRules(about.Style), .. FormatRules(compilation, about), walk], new CompilationWithAnalyzersOptions(
            new AnalyzerOptions(options.AdditionalFiles, settings.Values), onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false)).GetAnalyzerDiagnosticsAsync(stop);
        var lint = found.Where(d => d.Severity != DiagnosticSeverity.Hidden && !d.IsSuppressed && (d.Id == "AD0001" || (d.Id.StartsWith("IDE", StringComparison.Ordinal) && d.Location.IsInSource && !about.IsGenerated(d.Location.SourceTree!.FilePath))))
            .Select(d => new Finding("lint", d.Id, d.Location.SourceTree?.FilePath ?? about.Project, d.Location.GetLineSpan().StartLinePosition.Line + 1, d.GetMessage()));
        var imports = await Imports.Run(compilation, settings.Values, t => about.IsGenerated(t.FilePath) || settings.IsLeftOut(t));
        walk.Failure?.Throw();
        var (uses, inner, flows) = walk.Usage!.Collect();
        var comments = compilation.SyntaxTrees.Where(t => !about.IsGenerated(t.FilePath)).Select(t => (t.FilePath, Text: t.GetText()))
            .Concat(options.AdditionalFiles.Where(f => Web.IsPage(f.Path)).Select(f => (FilePath: f.Path, Text: f.GetText(stop)!)))
            .Select(t => (t.FilePath, Words: DeadCode.Comments(t.Text.Lines.Select(l => l.ToString())))).Where(c => c.Words.Count > 0);
        return new Sheet([.. lint, .. imports], walk.Declarations!.Types(), inner, uses, comments.ToDictionary(c => c.FilePath, c => c.Words, StringComparer.Ordinal)) { Read = Read(compilation), Flows = flows };
    }

    // The checksums that the compiler itself puts into its debug information, so of the bytes that it read.
    private static List<(string How, string Path, string Sum)> Read(CSharpCompilation built) =>
    [
        .. built.SyntaxTrees.Where(t => Path.IsPathRooted(t.FilePath)).Select(t => (Tree: t, Text: t.GetText())).SelectMany(t => Included(t.Tree.FilePath, t.Text).Prepend((t.Text.ChecksumAlgorithm == SourceHashAlgorithm.Sha1 ? "SHA1" : "SHA256", t.Tree.FilePath, Convert.ToHexString(t.Text.GetChecksum().AsSpan())))),
        .. built.References.OfType<PortableExecutableReference>().Where(r => r.FilePath is not null).Select(r => (Sheet.Version, r.FilePath!, (r.GetMetadata() is AssemblyMetadata a ? a.GetModules()[0] : (ModuleMetadata)r.GetMetadata()).GetModuleVersionId().ToString())),
    ];

    // `<include file="..." />` in a comment.
    private static IEnumerable<(string How, string Path, string Sum)> Included(string source, SourceText text) => text.Lines.Select(l => l.ToString()).Where(l => l.Contains("<include", StringComparison.Ordinal))
        .SelectMany(l => Regex.Matches(l, "<include[^>]*\\sfile\\s*=\\s*[\"']([^\"']+)")).Select(m => Path.GetFullPath(m.Groups[1].Value, Path.GetDirectoryName(source)!)).Distinct()
        .Select(f => ("include", f, File.Exists(f) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) : ""));

    private static IEnumerable<DiagnosticAnalyzer> StyleRules(string folder) => new[] { "Microsoft.CodeAnalysis.CodeStyle.dll", "Microsoft.CodeAnalysis.CSharp.CodeStyle.dll" }.SelectMany(f =>
    {
        var file = new AnalyzerFileReference(Path.Combine(folder, f), Loader.Instance);
        file.AnalyzerLoadFailed += (_, e) => throw new InvalidOperationException(e.Message);
        return file.GetAnalyzers(LanguageNames.CSharp);
    });

    // Of `x is T && ((T)x).Y` only `dotnet format` knows the rule. Its file is large, so it is not read for code that has no such thing.
    private static IEnumerable<DiagnosticAnalyzer> FormatRules(CSharpCompilation compilation, About about) =>
        compilation.SyntaxTrees.AsParallel().Any(t => !about.IsGenerated(t.FilePath) && Casts(t.GetRoot()))
            ? [(DiagnosticAnalyzer)Activator.CreateInstance(Own.LoadFromAssemblyPath(Path.Combine(about.Format, "Microsoft.CodeAnalysis.CSharp.Features.dll")).GetTypes().Single(t => t.Name == "CSharpIsAndCastCheckWithoutNameDiagnosticAnalyzer"), nonPublic: true)!]
            : [];

    private static bool Casts(SyntaxNode root)
    {
        var asked = root.DescendantNodes().OfType<BinaryExpressionSyntax>().Where(b => b.IsKind(SyntaxKind.IsExpression)).Select(b => b.Right.WithoutTrivia().ToString()).ToHashSet(StringComparer.Ordinal);
        return asked.Count > 0 && root.DescendantNodes().OfType<CastExpressionSyntax>().Any(c => asked.Contains(c.Type.WithoutTrivia().ToString()));
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public static readonly Loader Instance = new();

        public void AddDependencyLocation(string fullPath)
        {
        }

        public System.Reflection.Assembly LoadFromPath(string fullPath) => Own.LoadFromAssemblyPath(fullPath);
    }

    /// <summary>One of the rules, so that it shares with them what the compiler finds out about the code: that is most of the work.</summary>
#pragma warning disable RS1001 // it is not for the compiler to find
    private sealed class Walk(About about) : DiagnosticAnalyzer
    {
        public Usage? Usage { get; private set; }

        public Declarations? Declarations { get; private set; }

        /// <summary>The compiler goes on after it, and then the next error would hide it.</summary>
        public System.Runtime.ExceptionServices.ExceptionDispatchInfo? Failure { get; private set; }

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [new("DNWALK", "Walk", "Walk", "DnCheck", DiagnosticSeverity.Hidden, isEnabledByDefault: true, customTags: WellKnownDiagnosticTags.NotConfigurable)];

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
            context.RegisterCompilationStartAction(start =>
            {
                try
                {
                    var names = new Names(about.Project, about.Owners(start.Compilation));
                    this.Declarations = new Declarations(start.Compilation, names, about.IsGenerated);
                    this.Usage = new Usage(start.Compilation, names, this.Declarations);
                }
                catch (Exception e)
                {
                    this.Failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
                    return;
                }
                start.RegisterSemanticModelAction(m => this.Usage.Walk(m.SemanticModel));
            });
        }
    }
}

/// <summary>The build's own settings for each file, also for the copy of a file that was read again with its doc comments.</summary>
internal sealed class Settings(AnalyzerConfigOptionsProvider values, SyntaxTreeOptionsProvider? severities) : SyntaxTreeOptionsProvider
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SyntaxTree, SyntaxTree> first = new();

    public AnalyzerConfigOptionsProvider Values => new Provider(this, values);

    // The compiler keeps the `..` in a path, and then a file that two projects share has two names.
    public SyntaxTree WithDocs(SyntaxTree tree)
    {
        var path = Path.IsPathRooted(tree.FilePath) ? Path.GetFullPath(tree.FilePath) : tree.FilePath;
        if (tree.Options.DocumentationMode != DocumentationMode.None && path == tree.FilePath) return tree;
        var copy = CSharpSyntaxTree.ParseText(tree.GetText(), (CSharpParseOptions)tree.Options.WithDocumentationMode(tree.Options.DocumentationMode == DocumentationMode.None ? DocumentationMode.Parse : tree.Options.DocumentationMode), path);
        this.first[copy] = tree;
        return copy;
    }

    private SyntaxTree First(SyntaxTree tree) => this.first.GetValueOrDefault(tree, tree);

    public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) => severities?.IsGenerated(this.First(tree), cancellationToken) ?? GeneratedKind.Unknown;

    /// <summary>Whether style rules leave this file out: `generated_code` in .editorconfig decides, else its name or first comment, as in the compiler.</summary>
    public bool IsLeftOut(SyntaxTree tree) => this.IsGenerated(tree, CancellationToken.None) switch
    {
        GeneratedKind.MarkedGenerated => true,
        GeneratedKind.NotGenerated => false,
        _ => Regex.IsMatch(Path.GetFileName(tree.FilePath), @"^TemporaryGeneratedFile_|\.(designer|generated|g|g\.i)\.[^.]*$", RegexOptions.IgnoreCase)
            || tree.GetRoot().GetLeadingTrivia().Any(t => t.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia && Regex.IsMatch(t.ToString(), "<auto-?generated")),
    };

    public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
    {
        severity = ReportDiagnostic.Default;
        return severities?.TryGetDiagnosticValue(this.First(tree), diagnosticId, cancellationToken, out severity) == true;
    }

    public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
    {
        severity = ReportDiagnostic.Default;
        return severities?.TryGetGlobalDiagnosticValue(diagnosticId, cancellationToken, out severity) == true;
    }

    private sealed class Provider(Settings owner, AnalyzerConfigOptionsProvider values) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => values.GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => values.GetOptions(owner.First(tree));

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => values.GetOptions(textFile);
    }
}

/// <summary>What MSBuild says about the project that is being compiled: one `key=value` per line.</summary>
internal sealed record About(string Project, string Facts, string Style, string Format, string Own, List<(string File, string Project)> References)
{
    public static ILookup<string, string> Lines(IEnumerable<string> text) => text.Select(l => l.Split('=', 2)).Where(l => l.Length == 2).ToLookup(l => l[0], l => l[1], StringComparer.Ordinal);

    public static About Load(IEnumerable<string> text)
    {
        var lines = Lines(text);
        return new About(lines["project"].First(), lines["facts"].First(), lines["style"].First(), lines["format"].First(), lines["own"].First(),
            [.. lines["reference"].Select(r => r.Split('|')).Where(r => r[1].Length > 0).Select(r => (r[0], r[1]))]);
    }

    public Dictionary<IAssemblySymbol, string> Owners(Compilation compilation)
    {
        var owners = new Dictionary<IAssemblySymbol, string>(SymbolEqualityComparer.Default) { [compilation.Assembly] = this.Project };
        var projects = this.References.ToDictionary(r => Path.GetFullPath(r.File), r => r.Project, StringComparer.Ordinal);
        foreach (var reference in compilation.References.OfType<PortableExecutableReference>())
        {
            if (projects.TryGetValue(Path.GetFullPath(reference.FilePath ?? "/"), out var owner) && compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly) owners[assembly] = owner;
        }
        return owners;
    }

    public bool IsGenerated(string path) => !Path.IsPathRooted(path) || path.StartsWith(this.Own, StringComparison.Ordinal) || path.EndsWith(".g.cs", StringComparison.Ordinal) || path.EndsWith(".Designer.cs", StringComparison.Ordinal);
}
