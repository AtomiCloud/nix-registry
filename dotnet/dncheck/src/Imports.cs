using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using RoslynProject = Microsoft.CodeAnalysis.Project;

namespace DnCheck;

/// <summary>The order of `using` lines, by the SDK's own copy of the code behind `dotnet format`. As there, only where one of two settings asks for it.</summary>
internal static class Imports
{
    private static readonly string[] Asks = ["dotnet_sort_system_directives_first", "dotnet_separate_import_directive_groups"];

    private static readonly Lazy<MefHostServices> Host = new(() => MefHostServices.Create(new[] { "Microsoft.CodeAnalysis.Workspaces", "Microsoft.CodeAnalysis.CSharp.Workspaces" }.Select(n => Facts.Own.LoadFromAssemblyPath(Path.Combine(Facts.Format!, n + ".dll")))));

    public static async Task<List<Finding>> Run(CSharpCompilation compilation, AnalyzerConfigOptionsProvider options, Func<SyntaxTree, bool> isLeftOut)
    {
        var trees = compilation.SyntaxTrees.Where(t => !isLeftOut(t) && HasSome(t)).Select(t => (Tree: t, Settings: Settings(options.GetOptions(t)))).Where(t => t.Settings.Length > 0).ToList();
        if (trees.Count == 0) return [];

        using var workspace = new AdhocWorkspace(Host.Value);
        var findings = await Task.WhenAll(trees.GroupBy(t => t.Settings).SelectMany(group =>
        {
            var project = workspace.AddProject(group.Key, LanguageNames.CSharp).WithParseOptions(compilation.SyntaxTrees[0].Options)
                .AddAnalyzerConfigDocument(".editorconfig", SourceText.From("root = true\n[*]\n" + group.Key), filePath: "/.editorconfig").Project;
            return group.Select(t => Task.Run(() => Check(project, t.Tree)));
        }));
        return [.. findings.SelectMany(f => f)];
    }

    private static bool HasSome(SyntaxTree tree) => tree.GetRoot().DescendantNodesAndSelf(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
        .Any(n => n is CompilationUnitSyntax { Usings.Count: > 0 } or CompilationUnitSyntax { Externs.Count: > 0 } or BaseNamespaceDeclarationSyntax { Usings.Count: > 0 } or BaseNamespaceDeclarationSyntax { Externs.Count: > 0 });

    private static string Settings(AnalyzerConfigOptions options) => string.Concat(Asks.Select(a => options.TryGetValue(a, out var value) ? $"{a} = {value}\n" : ""));

    private static async Task<IEnumerable<Finding>> Check(RoslynProject project, SyntaxTree tree)
    {
        var text = await tree.GetTextAsync();
        var document = project.AddDocument("Checked.cs", text, filePath: "/Checked.cs");
        var changed = await (await Formatter.OrganizeImportsAsync(document)).GetTextAsync();
        return changed.GetTextChanges(text).Select(c => new Finding("lint", "IMPORTS", tree.FilePath, text.Lines.GetLineFromPosition(c.Span.Start).LineNumber + 1, "The using lines are not in order")).DistinctBy(f => f.Line);
    }
}
