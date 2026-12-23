using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DnCheck;

internal sealed record LoadedProject(ProjectRecord Record, CSharpCompilation Compilation, bool IsTest);

/// <summary>Rebuilds every project's compilation from its recorded compiler arguments, without MSBuild.</summary>
internal static class Workspace
{
    public static bool IsGenerated(string path) =>
        path.Contains("/obj/", StringComparison.Ordinal) || path.Contains("\\obj\\", StringComparison.Ordinal)
        || path.EndsWith(".g.cs", StringComparison.Ordinal) || path.EndsWith(".Designer.cs", StringComparison.Ordinal);

    public static List<LoadedProject> Load(List<ProjectRecord> records, Func<ProjectRecord, bool> isTest)
    {
        var parsed = records.AsParallel().AsOrdered().Select(Parse).ToList();
        var byOutput = new Dictionary<string, Parsed>(StringComparer.Ordinal);
        foreach (var p in parsed)
        {
            foreach (var output in p.Outputs) byOutput[output] = p;
        }

        var metadata = new ConcurrentDictionary<string, PortableExecutableReference>(StringComparer.Ordinal);
        var done = new Dictionary<Parsed, CSharpCompilation>();
        CSharpCompilation Build(Parsed p)
        {
            if (done.TryGetValue(p, out var ready)) return ready;
            var references = new List<MetadataReference>();
            foreach (var reference in p.Arguments.MetadataReferences)
            {
                var path = Path.GetFullPath(reference.Reference, p.Directory);
                references.Add(byOutput.TryGetValue(path, out var project) && project != p
                    ? Build(project).ToMetadataReference(reference.Properties.Aliases, reference.Properties.EmbedInteropTypes)
                    : metadata.GetOrAdd(path, file => MetadataReference.CreateFromFile(file)).WithProperties(reference.Properties));
            }
            var compilation = CSharpCompilation.Create(
                p.Arguments.CompilationName ?? p.Record.Name, p.Trees, references, p.Arguments.CompilationOptions);
            return done[p] = Generate(p, compilation);
        }
        return [.. parsed.Select(p => new LoadedProject(p.Record, Build(p), isTest(p.Record)))];
    }

    private static CSharpCompilation Generate(Parsed p, CSharpCompilation compilation)
    {
        var generators = p.Arguments.AnalyzerReferences
            .Select(a => new AnalyzerFileReference(Path.GetFullPath(a.FilePath, p.Directory), Loader.Instance))
            .SelectMany(a => a.GetGenerators(LanguageNames.CSharp))
            .ToImmutableArray();
        if (generators.IsEmpty) return compilation;
        var texts = p.Arguments.AdditionalFiles.Select(f => (AdditionalText)new FileText(Path.GetFullPath(f.Path, p.Directory))).ToImmutableArray();
        var configs = AnalyzerConfigSet.Create(p.Arguments.AnalyzerConfigPaths
            .Select(c => AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(c)), c)).ToList());
        CSharpGeneratorDriver.Create(generators, texts, p.Arguments.ParseOptions, new ConfigOptions(configs))
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
        // CS8784 and CS8785: a generator crashed, so code is missing and "unused" would be a guess.
        if (diagnostics.FirstOrDefault(d => d.Id is "CS8784" or "CS8785") is { } crash)
            throw new InvalidOperationException($"{p.Record.Name}: {crash.GetMessage()}");
        return (CSharpCompilation)updated;
    }

    private static Parsed Parse(ProjectRecord record)
    {
        var directory = Path.GetDirectoryName(record.Path)!;
        var arguments = CSharpCommandLineParser.Default.Parse(record.Arguments, directory, sdkDirectory: null);
        var options = arguments.ParseOptions.WithDocumentationMode(DocumentationMode.None);
        var trees = arguments.SourceFiles.AsParallel().AsOrdered().Select(file =>
        {
            using var stream = File.OpenRead(file.Path);
            return CSharpSyntaxTree.ParseText(SourceText.From(stream, Encoding.UTF8), options, file.Path);
        }).ToList();
        var outputs = new List<string>();
        if (arguments.OutputFileName is { } name) outputs.Add(Path.GetFullPath(Path.Combine(arguments.OutputDirectory, name)));
        if (arguments.OutputRefFilePath is { } reference)
        {
            // The compiler writes refint/X.dll; MSBuild copies it to ref/X.dll, which is what other projects reference.
            var full = Path.GetFullPath(reference, directory);
            outputs.Add(full);
            var folder = Path.GetDirectoryName(full)!;
            if (Path.GetFileName(folder) == "refint") outputs.Add(Path.Combine(Path.GetDirectoryName(folder)!, "ref", Path.GetFileName(full)));
        }
        return new Parsed(record, directory, arguments, trees, outputs);
    }

    private sealed record Parsed(ProjectRecord Record, string Directory, CSharpCommandLineArguments Arguments, List<SyntaxTree> Trees, List<string> Outputs);

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public static readonly Loader Instance = new();
        private readonly ConcurrentDictionary<string, string> known = new();

        private Loader() => AssemblyLoadContext.Default.Resolving += (context, name) =>
            name.Name is { } n && this.known.TryGetValue(n, out var path) ? context.LoadFromAssemblyPath(path) : null;

        public void AddDependencyLocation(string fullPath) => this.known.TryAdd(Path.GetFileNameWithoutExtension(fullPath), fullPath);

        public System.Reflection.Assembly LoadFromPath(string fullPath) => AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);
    }

    private sealed class FileText(string path) : AdditionalText
    {
        public override string Path => path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From(File.ReadAllText(path), Encoding.UTF8);
    }

    private sealed class ConfigOptions(AnalyzerConfigSet set) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Bag(set.GlobalConfigOptions.AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Bag(set.GetOptionsForSourcePath(tree.FilePath).AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Bag(set.GetOptionsForSourcePath(textFile.Path).AnalyzerOptions);

        private sealed class Bag(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
