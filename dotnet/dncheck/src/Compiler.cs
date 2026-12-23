using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace DnCheck;

/// <summary>A file is no longer what it was when this run started.</summary>
internal sealed class Changed(string file) : Exception
{
    public string File { get; } = file;
}

/// <summary>The code does not compile.</summary>
/// <param name="isSure">A rule says so, and MSBuild runs no rules here. Otherwise a build may still know better.</param>
internal sealed class BrokenCode(List<string> errors, bool isSure) : Exception(string.Join('\n', errors.Distinct().Order(StringComparer.Ordinal)))
{
    public BrokenCode(IEnumerable<Diagnostic> found, bool isSure)
        : this([.. found.Where(d => d is { Severity: DiagnosticSeverity.Error, IsSuppressed: false }).Select(e => e.ToString())], isSure)
    {
    }

    public List<string> Errors { get; } = errors;

    public bool IsSure { get; } = isSure;
}

/// <summary>
/// Makes the sheet of every project from the compiler arguments of the last build, with the compiler of that build, in this process.
/// A sheet is kept under a name made from everything it depends on, so only projects whose inputs differ are compiled.
/// </summary>
/// <param name="stamps">The state of the files that the answer is about. A file that is no longer in that state stops the run.</param>
internal sealed class Compiler(List<Project> projects, Scope scope, Dictionary<string, string> stamps, Store store)
{
    private readonly ConcurrentDictionary<Project, Lazy<Task<Made>>> made = new();
    private readonly ConcurrentDictionary<Project, Lazy<Task<string>>> tools = new();
    private readonly ConcurrentDictionary<string, PortableExecutableReference> metadata = new(Paths.Comparer);
    private readonly ILookup<string, Project> byPath = projects.SelectMany(p => new[] { p.Reference, p.Output, p.Built }.OfType<string>().Distinct(Paths.Comparer).Select(path => (path, p))).ToLookup(p => p.path, p => p.p, Paths.Comparer);

    // A copy of one of our assemblies, wherever it was put, is still that project.
    private readonly ILookup<string, Project> byName = projects.ToLookup(p => p.Assembly, Paths.Comparer);

    private readonly Dictionary<Project, Project> firsts = projects.GroupBy(p => (p.File, p.Framework)).SelectMany(g => g.Skip(1).Select(p => (p, First: g.First()))).ToDictionary(p => p.p, p => p.First);

    private readonly SemaphoreSlim turns = new(Math.Clamp(Environment.ProcessorCount, 1, 8));

    /// <summary>The names of the sheets, in the order of the projects.</summary>
    public async Task<List<(string Name, Sheet Sheet)>> Run()
    {
        var broken = new ConcurrentDictionary<Project, BrokenCode>();
        var sheets = await Task.WhenAll(projects.Select(async p =>
        {
            try
            {
                var one = await this.Make(p);
                return (one.Name, await one.Sheet);
            }
            catch (BrokenCode e)
            {
                broken[p] = e;
                return default;
            }
        }));
        if (broken.IsEmpty) return [.. sheets];

        // As a build does: it stops at the first configuration that fails, and what uses a broken project is not looked at.
        var first = projects.First(broken.ContainsKey).Configuration;
        var causes = broken.Where(b => b.Key.Configuration == first && !this.Below(b.Key).Any(broken.ContainsKey)).Select(b => b.Value).ToList();
        throw new BrokenCode([.. causes.SelectMany(c => c.Errors)], causes.TrueForAll(c => c.IsSure));
    }

    // Every project that this one is built from.
    private HashSet<Project> Below(Project project)
    {
        var seen = new HashSet<Project>();
        var left = new Stack<Project>([project]);
        while (left.TryPop(out var one))
        {
            foreach (var other in one.References.Concat(one.Analyzers).Select(r => this.Ours(one.Full(r), one)).OfType<Project>().Where(seen.Add)) left.Push(other);
        }
        return seen;
    }

    /// <param name="Reference">The assembly that others compile against.</param>
    private sealed record Made(string Name, string Reference, Task<Sheet> Sheet);

    private Project? Ours(string path, Project user)
    {
        var project = Best(this.byPath[path]) ?? (scope.IsImmutable(path) ? null : Best(this.byName[Path.GetFileName(path)]));
        return project != user ? project : null;

        Project? Best(IEnumerable<Project> projects) => projects.OrderBy(p => p.Configuration != user.Configuration).FirstOrDefault();
    }

    // Most projects are the same code in Debug as in Release: then one look at it does for both.
    private async Task<Made?> SameAsFirst(Project project)
    {
        if (!this.firsts.TryGetValue(project, out var first)) return null;
        var made = await this.Make(first);
        var symbols = (await made.Sheet).Symbols;
        return this.Outline(project, symbols) == this.Outline(first, symbols) && await SameReferences() ? made : null;

        async Task<bool> SameReferences()
        {
            var pairs = project.References.Concat(project.Analyzers).Select(r => this.Ours(project.Full(r), project)).Zip(first.References.Concat(first.Analyzers).Select(r => this.Ours(first.Full(r), first)));
            foreach (var (one, other) in pairs)
            {
                if (one is not null && other is not null && (await this.Make(one)).Name != (await this.Make(other)).Name) return false;
            }
            return true;
        }
    }

    // Everything the compiler is given, but for where its output goes and the symbols that no source asks about.
    private string Outline(Project project, HashSet<string> symbols)
    {
        var text = new StringBuilder().AppendJoin(',', project.Parsed.ParseOptions.PreprocessorSymbolNames.Where(symbols.Contains).Order(StringComparer.Ordinal)).AppendLine();
        foreach (var argument in project.Switches.Where(a => !NoMatter.Any(n => a.StartsWith(n, StringComparison.OrdinalIgnoreCase)))) text.AppendLine(argument);
        // Whether there is a doc file says whether doc comments are looked at. A resource has a name of its own after the file's.
        text.AppendLine(project.Parsed.DocumentationPath is null ? "" : "/doc");
        foreach (var argument in project.Switches.Where(a => a.StartsWith("/resource:", StringComparison.OrdinalIgnoreCase))) text.AppendLine(argument[(argument.IndexOf(',') + 1)..]);
        foreach (var path in project.References.Concat(project.Analyzers)) text.AppendLine(this.Ours(path, project)?.File ?? path);
        foreach (var file in project.Sources.Concat(project.Settings).Concat(project.Others).Where(f => !f.EndsWith(".AssemblyInfo.cs", StringComparison.Ordinal)))
            text.Append(!scope.IsOwn(file) ? file : Path.GetFileName(file)).Append('=').AppendLine(this.StampOf(project, file));
        return text.ToString();
    }

    private static readonly string[] NoMatter =
        ["/define:", "/optimize", "/debug", "/out:", "/refout:", "/pdb:", "/doc:", "/reference:", "/analyzer:", "/analyzerconfig:", "/additionalfile:", "/embed", "/generatedfilesout:", "/resource:", "/sourcelink:"];

    private Task<Made> Make(Project project) => this.made.GetOrAdd(project, p => new(() => Task.Run(() => this.MakeNow(p)))).Value;

    private async Task<Made> MakeNow(Project project)
    {
        // Nonsense in the arguments themselves, such as an unknown language version.
        if (project.Parsed.Errors.Any(e => e.Severity == DiagnosticSeverity.Error)) throw new BrokenCode(project.Parsed.Errors, isSure: false);
        if (project.Sources.FirstOrDefault(s => project.CopyOf(s) is null && !File.Exists(s)) is { } gone) throw new BrokenCode([Diagnostic.Create("CS2001", "Compiler", $"Source file '{gone}' could not be found", DiagnosticSeverity.Error, DiagnosticSeverity.Error, true, 0)], isSure: false);
        if (await this.SameAsFirst(project) is { } same) return same;
        var references = await Task.WhenAll(project.Parsed.MetadataReferences.Select(async r =>
        {
            var path = project.Full(r.Reference);
            return (Owner: this.Ours(path, project), Path: this.Ours(path, project) is { } other ? (await this.Make(other)).Reference : project.CopyOf(path) ?? path, r.Properties);
        }));
        var analyzers = await Task.WhenAll(project.Analyzers.Select(async a => this.Ours(a, project) is { } other ? await this.Tool(other) : a));

        var name = this.NameOf(project, references.Select(r => r.Path).Concat(analyzers));
        var place = store.Sheet(name);
        if (File.Exists(place))
        {
            var sheet = DnCheck.Sheet.Load(place);
            if (File.Exists(store.Assembly(sheet.Reference)) && sheet.Opened.All(o => this.StampOf(project, o.Key) == o.Value)) return new Made(name, store.Assembly(sheet.Reference), Task.FromResult(sheet));
        }

        await this.turns.WaitAsync();
        try
        {
            var inputs = this.Read(project, analyzers);
            var rules = Task.Run(() => Lint.Rules(project, inputs.Severities, inputs.Analyzers));
            var links = references.Select(r => (r.Owner, Reference: this.metadata.GetOrAdd(r.Path, p => MetadataReference.CreateFromFile(p)).WithProperties(r.Properties))).ToList();
            var opened = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var told = new List<Diagnostic>(project.Parsed.Errors);
            var compilation = this.Compile(project, inputs, links.Select(l => l.Reference), opened, told);

            using var face = new MemoryStream();
            var emitted = compilation.Emit(face, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false));
            if (!emitted.Success) throw new BrokenCode(compilation.GetDiagnostics(), isSure: false);
            var reference = store.Keep(face, project.Assembly);

            // Symbols belong to one compilation, and the rules work on a copy of it.
            Names NamesIn(Compilation from)
            {
                var owners = new Dictionary<IAssemblySymbol, string>(SymbolEqualityComparer.Default) { [from.Assembly] = Shown(project) };
                foreach (var (owner, link) in links)
                {
                    if (owner is not null && from.GetAssemblyOrModuleSymbol(link) is IAssemblySymbol assembly) owners[assembly] = Shown(owner);
                }
                return new Names(Shown(project), owners);
            }
            var rest = Task.Run(async () =>
            {
                var sheet = await this.Analyze(project, inputs, await rules, compilation, NamesIn, reference, opened, told);
                sheet.Save(place);
                return sheet;
            });
            return new Made(name, store.Assembly(reference), rest);
        }
        finally
        {
            this.turns.Release();
        }

        string Shown(Project p) => Paths.Shown(store.Root, p.File);
    }

    /// <summary>A project that others use as an analyzer or generator, compiled in full.</summary>
    private Task<string> Tool(Project project) => this.tools.GetOrAdd(project, p => new(() => Task.Run(async () =>
    {
        var made = await this.Make(p);
        var place = store.Tool(made.Name, p.Assembly);
        Loader.Instance.Stands(place, p.Output ?? place);
        if (File.Exists(place)) return place;
        var references = await Task.WhenAll(p.Parsed.MetadataReferences.Select(async r => this.Ours(p.Full(r.Reference), p) is { } other ? (await this.Make(other)).Reference : p.Full(r.Reference)));
        var inputs = this.Read(p, [.. p.Analyzers]);
        var compilation = this.Compile(p, inputs, references.Zip(p.Parsed.MetadataReferences, (path, r) => MetadataReference.CreateFromFile(path).WithProperties(r.Properties)), [], []);
        using var code = new MemoryStream();
        var emitted = compilation.Emit(code, options: p.Parsed.EmitOptions, manifestResources: p.Parsed.ManifestResources);
        if (!emitted.Success) throw new BrokenCode(emitted.Diagnostics, isSure: false);
        Store.Write(place, code);
        return place;
    }))).Value;

    // The compiler that is really running.
    private static readonly string Self = $"{typeof(CSharpCompilation).Assembly.Location} {typeof(CSharpCompilation).Assembly.ManifestModule.ModuleVersionId}";

    // Everything that can change the sheet: the compiler and its arguments, and the content of each file it reads.
    private string NameOf(Project project, IEnumerable<string> libraries)
    {
        var parts = new StringBuilder().AppendLine(Self).AppendLine(project.RoslynDir).AppendLine(project.Sdk).AppendLine(stamps.GetValueOrDefault("sdk:version")).AppendLine(Paths.Shown(store.Root, project.File));
        foreach (var argument in project.Switches) parts.AppendLine(argument);
        foreach (var file in project.Sources.Concat(project.Settings).Concat(project.Others)) parts.Append(file).Append('=').AppendLine(this.StampOf(project, file));
        foreach (var file in libraries) parts.Append(Path.GetFileName(file)).Append('=').AppendLine(this.StampOf(project, file));
        return Stamps.Hash(Encoding.UTF8.GetBytes(parts.ToString()));
    }

    // What the store holds is named after its content.
    private string StampOf(Project project, string file) =>
        store.Holds(file) ? file : project.CopyOf(file) is { } copy ? Stamps.Hash(File.ReadAllBytes(copy)) : stamps.GetValueOrDefault(file) ?? Stamps.Of(file, scope.IsImmutable(file));

    private sealed record Inputs(List<SyntaxTree> Trees, List<FileText> Texts, Severities Severities, List<AnalyzerFileReference> Analyzers);

    private Inputs Read(Project project, string[] analyzers)
    {
        var options = project.Parsed.ParseOptions;
        // The style rules look into doc comments, also where no doc file is asked for.
        if (options.DocumentationMode == DocumentationMode.None) options = options.WithDocumentationMode(DocumentationMode.Parse);
        var trees = project.Sources.AsParallel().AsOrdered().Select(file => CSharpSyntaxTree.ParseText(this.Text(project, file), options, file)).ToList();
        var texts = project.Parsed.AdditionalFiles.Select(f => project.Full(f.Path)).Select(f => new FileText(f, project.CopyOf(f) is null && !File.Exists(f) ? null : this.Text(project, f))).ToList();
        var configs = project.Parsed.AnalyzerConfigPaths.Select(project.Full).Select(c => (c, this.Text(project, c))).ToList();
        return new Inputs(trees, texts, new Severities(configs), [.. analyzers.Select(a => new AnalyzerFileReference(a, Loader.Instance))]);
    }

    private SourceText Text(Project project, string file)
    {
        var copy = project.CopyOf(file);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(copy ?? file);
        }
        catch (FileNotFoundException) when (stamps.ContainsKey(file))
        {
            throw new Changed(file);
        }
        if (copy is null && stamps.TryGetValue(file, out var stamp) && !scope.IsImmutable(file) && stamp != Stamps.Hash(bytes)) throw new Changed(file);
        return SourceText.From(new MemoryStream(bytes), Encoding.UTF8, project.Parsed.ChecksumAlgorithm);
    }

    private CSharpCompilation Compile(Project project, Inputs inputs, IEnumerable<MetadataReference> references, ConcurrentDictionary<string, string> opened, List<Diagnostic> told)
    {
        var parsed = project.Parsed;
        foreach (var file in KeyFiles(project, inputs.Trees)) opened[file] = this.StampOf(project, file);
        var options = parsed.CompilationOptions
            .WithAssemblyIdentityComparer(DesktopAssemblyIdentityComparer.Default)
            .WithStrongNameProvider(new DesktopStrongNameProvider(parsed.KeyFileSearchPaths))
            .WithXmlReferenceResolver(new Includes(project.Folder, file => opened[file] = this.StampOf(project, file)))
            .WithSourceReferenceResolver(new SourceFileResolver([], project.Folder))
            .WithSyntaxTreeOptionsProvider(inputs.Severities);
        var compilation = CSharpCompilation.Create(parsed.CompilationName ?? project.Name, inputs.Trees, references, options);

        var generators = inputs.Analyzers.SelectMany(a => Generators(a)).ToImmutableArray();
        if (generators.IsEmpty) return compilation;
        CSharpGeneratorDriver.Create(generators, inputs.Texts, (CSharpParseOptions)inputs.Trees.FirstOrDefault()?.Options! ?? parsed.ParseOptions, inputs.Severities.Options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
        Unread(inputs);
        // CS8784 and CS8785: a generator crashed, so code is missing and "unused" would be a guess.
        if (diagnostics.FirstOrDefault(d => d.Id is "CS8784" or "CS8785") is { } crash) throw new InvalidOperationException($"{project.Name}: {crash.GetMessage()}");
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)) throw new BrokenCode(diagnostics, isSure: false);
        told.AddRange(diagnostics);
        return (CSharpCompilation)updated;
    }

    private static ImmutableArray<ISourceGenerator> Generators(AnalyzerFileReference reference)
    {
        AnalyzerLoadFailureEventArgs? failure = null;
        reference.AnalyzerLoadFailed += (_, e) => failure = e.ErrorCode == AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers ? failure : e;
        var generators = reference.GetGenerators(LanguageNames.CSharp);
        return failure is null ? generators : throw new InvalidOperationException($"{reference.FullPath} did not load, so the code it generates is missing: {failure.Message}");
    }

    // Every symbol that some `#if` looks at. A [Conditional] call is still code that is there.
    private static HashSet<string> Asked(IEnumerable<SyntaxTree> trees) => trees.AsParallel().Where(t => t.GetRoot().ContainsDirectives)
        .SelectMany(t => t.GetRoot().DescendantTrivia(descendIntoTrivia: false).Select(r => r.GetStructure()).OfType<ConditionalDirectiveTriviaSyntax>())
        .SelectMany(d => d.DescendantTokens()).Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText).ToHashSet(StringComparer.Ordinal);

    private async Task<Sheet> Analyze(Project project, Inputs inputs, ImmutableArray<DiagnosticAnalyzer> rules, CSharpCompilation compilation, Func<Compilation, Names> namesIn, string reference, ConcurrentDictionary<string, string> opened, List<Diagnostic> told)
    {
        await this.turns.WaitAsync();
        try
        {
            bool IsGenerated(string path) => scope.IsGenerated(path) || project.CopyOf(path) is not null;
            Declarations DeclarationsIn(Compilation from, Names names) => new(from, names, IsGenerated);
            var usage = new Usage.Rule(from =>
            {
                var names = namesIn(from);
                return new Usage(from, names, DeclarationsIn(from, names));
            });
            var lint = Task.Run(() => Lint.Run(project, compilation, rules.Add(usage), inputs.Severities, [.. inputs.Texts], IsGenerated));
            var imports = Imports.Run(compilation, inputs.Severities.Options, t => IsGenerated(t.FilePath) || inputs.Severities.IsLeftOut(t));
            using var win32 = Win32(project, compilation);
            var emitted = Task.Run(() => compilation.Emit(Stream.Null, win32Resources: win32, xmlDocumentationStream: project.Parsed.DocumentationPath is null ? null : Stream.Null, manifestResources: project.Parsed.ManifestResources, options: project.Parsed.EmitOptions));
            var types = Task.Run(DeclarationsIn(compilation, namesIn(compilation)).Types);
            var said = await Lint.Unsuppressed(compilation, (await emitted).Diagnostics, inputs.Analyzers, inputs.Severities, [.. inputs.Texts]);
            if (said.Any(d => d.Severity == DiagnosticSeverity.Error)) throw new BrokenCode(said, isSure: false);
            var findings = await lint;
            Unread(inputs);
            var (uses, inner) = usage.Collect(compilation);
            var comments = inputs.Trees.Where(t => !IsGenerated(t.FilePath)).Select(t => (t.FilePath, DeadCode.Comments(t.GetText().Lines.Select(l => l.ToString())))).Where(c => c.Item2.Count > 0);
            return new Sheet(reference, Asked(inputs.Trees), [.. findings, .. await imports], await types, inner, uses, comments.ToDictionary(c => c.FilePath, c => c.Item2, StringComparer.Ordinal), new(opened, StringComparer.Ordinal), [.. told.Concat(said).Where(d => d is { Severity: DiagnosticSeverity.Warning, IsSuppressed: false }).Select(this.Line).Distinct()]);
        }
        finally
        {
            this.turns.Release();
        }
    }

    private string Line(Diagnostic warning)
    {
        var at = warning.Location.GetMappedLineSpan();
        var place = at.IsValid && at.Path.Length > 0 ? $"{Paths.Shown(store.Root, at.Path)}({at.StartLinePosition.Line + 1},{at.StartLinePosition.Character + 1}): " : "";
        return $"{place}warning {warning.Id}: {warning.GetMessage()}";
    }

    // The compiler does not mind a missing file until a rule or generator asks for its text.
    private static void Unread(Inputs inputs)
    {
        if (inputs.Texts.Find(t => t.WasMissed) is { } gone) throw Missing("CS2001", $"Source file '{gone.Path}' could not be found");
    }

    private static BrokenCode Missing(string code, string message) => new([$"error {code}: {message}"], isSure: false);

    // What `csc` puts into the file besides code. It opens these itself, so the compiler's library knows nothing of them.
    private static Stream? Win32(Project project, CSharpCompilation compilation)
    {
        var parsed = project.Parsed;
        Stream? Open(string? file, string code, string what)
        {
            if (file is null) return null;
            var path = project.CopyOf(project.Full(file)) ?? project.Full(file);
            return File.Exists(path) ? new MemoryStream(File.ReadAllBytes(path)) : throw Missing(code, $"Error opening {what} '{file}'");
        }
        using (Open(parsed.SourceLink, "CS0016", "source link file"))
        {
            foreach (var file in parsed.EmbeddedFiles) Open(file.Path, "CS2001", "source file")!.Dispose();
        }
        if (parsed.Win32ResourceFile is { } resources) return Open(resources, "CS1719", "Win32 resource file");
        using var manifest = parsed.NoWin32Manifest ? null : Open(parsed.Win32Manifest, "CS1926", "Win32 manifest file");
        using var icon = Open(parsed.Win32Icon, "CS7064", "icon file");
        if (manifest is null && icon is null) return null;
        try
        {
            return compilation.CreateDefaultWin32Resources(versionResource: true, parsed.NoWin32Manifest, manifest, icon);
        }
        catch (Exception e) when (e is IOException or ArgumentException or OverflowException || e.GetType().Name == "ResourceException")
        {
            throw Missing("CS7065", $"Error building Win32 resources -- {e.Message}");
        }
    }

    // `[assembly: AssemblyKeyFile("my.snk")]`
    private static IEnumerable<string> KeyFiles(Project project, List<SyntaxTree> trees) => trees.Select(t => t.GetRoot()).OfType<CompilationUnitSyntax>().SelectMany(r => r.AttributeLists).SelectMany(l => l.Attributes)
        .Where(a => a.Name.ToString().Contains("AssemblyKeyFile", StringComparison.Ordinal)).SelectMany(a => a.DescendantTokens()).Where(t => t.IsKind(SyntaxKind.StringLiteralToken))
        .SelectMany(t => project.Parsed.KeyFileSearchPaths.Append(project.Folder).Select(f => Path.GetFullPath(t.ValueText.Length == 0 ? "." : t.ValueText, f)));

    /// <summary>Finds what `<include file="...">` in a doc comment names, and says where it looked.</summary>
    private sealed class Includes(string folder, Action<string> note) : XmlFileResolver(folder)
    {
        protected override bool FileExists(string? resolvedPath)
        {
            if (resolvedPath is not null) note(resolvedPath);
            return base.FileExists(resolvedPath);
        }
    }

    private sealed class FileText(string path, SourceText? text) : AdditionalText
    {
        public override string Path => path;

        /// <summary>Someone asked for the text, and there is none.</summary>
        public bool WasMissed { get; private set; }

        public override SourceText? GetText(CancellationToken cancellationToken = default)
        {
            this.WasMissed |= text is null;
            return text;
        }
    }
}
