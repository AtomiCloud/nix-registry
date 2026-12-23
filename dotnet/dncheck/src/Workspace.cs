using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DnCheck;

internal sealed record LoadedProject(CSharpCompilation Compilation, bool IsTest);

/// <summary>Rebuilds every project's compilation from its recorded compiler arguments, without MSBuild.</summary>
internal static class Workspace
{
    /// <summary>A generator's own output has no place on disk.</summary>
    public static bool IsGenerated(string path, Scope scope) => !Path.IsPathRooted(path) || scope.IsOwn(path) || path.EndsWith(".g.cs", StringComparison.Ordinal)
        || path.EndsWith(".Designer.cs", StringComparison.Ordinal);

    public static List<LoadedProject> Load(List<Project> projects, Func<Project, bool> isTest)
    {
        var parsed = projects.AsParallel().AsOrdered().Select(Parse).ToList();
        var byOutput = new Dictionary<string, Parsed>(Paths.Comparer);
        foreach (var p in parsed)
        {
            foreach (var output in p.Outputs) byOutput[output] = p;
        }
        // A copy of one of our assemblies, wherever it was put, is still that project.
        var byName = parsed.GroupBy(p => p.Project.Assembly, Paths.Comparer).ToDictionary(g => g.Key, g => g.First(), Paths.Comparer);

        var metadata = new ConcurrentDictionary<string, PortableExecutableReference>(StringComparer.Ordinal);
        var done = new Dictionary<Parsed, CSharpCompilation>();
        CSharpCompilation Build(Parsed p)
        {
            if (done.TryGetValue(p, out var ready)) return ready;
            var references = new List<MetadataReference>();
            foreach (var reference in p.Arguments.MetadataReferences)
            {
                var path = Path.GetFullPath(reference.Reference, p.Directory);
                references.Add((byOutput.TryGetValue(path, out var project) || byName.TryGetValue(Path.GetFileName(path), out project)) && project != p
                    ? Build(project).ToMetadataReference(reference.Properties.Aliases, reference.Properties.EmbedInteropTypes)
                    : metadata.GetOrAdd(path, file => MetadataReference.CreateFromFile(file)).WithProperties(reference.Properties));
            }
            var compilation = CSharpCompilation.Create(
                p.Arguments.CompilationName ?? p.Project.Name, p.Trees, references, p.Arguments.CompilationOptions);
            return done[p] = Generate(p, compilation);
        }
        return [.. parsed.Select(p => new LoadedProject(Build(p), isTest(p.Project)))];
    }

    private static CSharpCompilation Generate(Parsed p, CSharpCompilation compilation)
    {
        var generators = p.Arguments.AnalyzerReferences
            .Select(a => new AnalyzerFileReference(Path.GetFullPath(a.FilePath, p.Directory), Loader.Instance))
            .SelectMany(a => Generators(a))
            .ToImmutableArray();
        if (generators.IsEmpty) return compilation;
        var texts = p.Arguments.AdditionalFiles.Select(f => (AdditionalText)new FileText(Path.GetFullPath(f.Path, p.Directory))).ToImmutableArray();
        var configs = AnalyzerConfigSet.Create(p.Arguments.AnalyzerConfigPaths
            .Select(c => AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(c)), c)).ToList());
        CSharpGeneratorDriver.Create(generators, texts, p.Arguments.ParseOptions, new ConfigOptions(configs))
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
        // CS8784 and CS8785: a generator crashed, so code is missing and "unused" would be a guess.
        if (diagnostics.FirstOrDefault(d => d.Id is "CS8784" or "CS8785") is { } crash)
            throw new InvalidOperationException($"{p.Project.Name}: {crash.GetMessage()}");
        return (CSharpCompilation)updated;
    }

    private static ImmutableArray<ISourceGenerator> Generators(AnalyzerFileReference reference)
    {
        AnalyzerLoadFailureEventArgs? failure = null;
        reference.AnalyzerLoadFailed += (_, e) => failure = e.ErrorCode == AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers ? failure : e;
        var generators = reference.GetGenerators(LanguageNames.CSharp);
        return failure is null ? generators : throw new InvalidOperationException($"{reference.FullPath} did not load, so the code it generates is missing: {failure.Message}");
    }

    private static Parsed Parse(Project project)
    {
        var directory = project.Folder;
        var arguments = project.Parsed;
        var options = arguments.ParseOptions.WithDocumentationMode(DocumentationMode.None);
        var trees = arguments.SourceFiles.AsParallel().AsOrdered().Select(file =>
        {
            using var stream = File.OpenRead(file.Path);
            return CSharpSyntaxTree.ParseText(SourceText.From(stream, Encoding.UTF8), options, file.Path);
        }).ToList();
        return new Parsed(project, directory, arguments, trees, [.. new[] { project.Reference, project.Output }.OfType<string>()]);
    }

    private sealed record Parsed(Project Project, string Directory, CSharpCommandLineArguments Arguments, List<SyntaxTree> Trees, List<string> Outputs);

    // One context per folder, as the compiler does it: two projects may use two versions of one generator.
    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public static readonly Loader Instance = new();
        private readonly ConcurrentDictionary<string, string> known = new();
        private readonly ConcurrentDictionary<string, AssemblyLoadContext> folders = new();

        public void AddDependencyLocation(string fullPath) => this.known.TryAdd(Path.GetFileNameWithoutExtension(fullPath), fullPath);

        public Assembly LoadFromPath(string fullPath) =>
            this.folders.GetOrAdd(Path.GetDirectoryName(fullPath)!, folder => new Folder(folder, this.known)).LoadFromAssemblyPath(fullPath);

        private sealed class Folder(string folder, ConcurrentDictionary<string, string> known) : AssemblyLoadContext
        {
            protected override Assembly? Load(AssemblyName name)
            {
                // The compiler's own assemblies must be the ones already running.
                if (File.Exists(Path.Combine(Path.GetDirectoryName(typeof(CSharpCompilation).Assembly.Location)!, name.Name + ".dll"))) return null;
                var beside = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(beside) ? this.LoadFromAssemblyPath(beside) : known.TryGetValue(name.Name!, out var path) ? this.LoadFromAssemblyPath(path) : null;
            }
        }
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
