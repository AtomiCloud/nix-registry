using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DnCheck;

/// <summary>Loads analyzers and generators. One context per folder, as the compiler does it: two projects may use two versions of one.</summary>
internal sealed class Loader : IAnalyzerAssemblyLoader
{
    public static readonly Loader Instance = new();
    private readonly ConcurrentDictionary<string, string> known = new();
    private readonly ConcurrentDictionary<string, string> homes = new();
    private readonly ConcurrentDictionary<string, AssemblyLoadContext> folders = new();

    public void AddDependencyLocation(string fullPath) => this.known.TryAdd(Path.GetFileNameWithoutExtension(fullPath), fullPath);

    /// <summary>A generator of this solution, compiled by dncheck: what it depends on lies where the build puts it.</summary>
    public void Stands(string path, string forPath) => this.homes[path] = Path.GetDirectoryName(forPath)!;

    public Assembly LoadFromPath(string fullPath)
    {
        var folder = Path.GetDirectoryName(fullPath)!;
        return this.folders.GetOrAdd(folder, f => new Folder(this.homes.GetValueOrDefault(fullPath, f), this.known)).LoadFromAssemblyPath(fullPath);
    }

    private static readonly HashSet<string> Provided = [.. ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator).Select(p => Path.GetFileNameWithoutExtension(p))];

    private sealed class Folder(string folder, ConcurrentDictionary<string, string> known) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name)
        {
            // What .NET and the compiler bring must be what is already running, not a copy that some analyzer has beside it.
            if (Provided.Contains(name.Name!) || File.Exists(Path.Combine(Path.GetDirectoryName(typeof(CSharpCompilation).Assembly.Location)!, name.Name + ".dll"))) return null;
            var beside = Path.Combine(folder, name.Name + ".dll");
            return File.Exists(beside) ? this.LoadFromAssemblyPath(beside) : known.TryGetValue(name.Name!, out var path) ? this.LoadFromAssemblyPath(path) : null;
        }
    }
}
