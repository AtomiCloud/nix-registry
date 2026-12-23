using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DnCheck;

/// <summary>What the last run saw and answered. The same files, tool and options give the same answer, so no work is done.</summary>
internal sealed record Memory(string Key, Dictionary<string, string> Files, int ExitCode, string Output)
{
    // Anything not named here counts as an input: a needless run costs seconds, a wrong green costs trust.
    private static readonly HashSet<string> SkippedFolders = ["bin", "obj", "node_modules", "TestResults", "reports", "coverage"];
    private static readonly HashSet<string> SkippedFiles = [".md", ".trx", ".log"];

    public static string KeyOf(Options options) => string.Join('|',
        typeof(Memory).Assembly.ManifestModule.ModuleVersionId, SdkPath(), options.Root, options.Solution, options.Configuration, options.Lint, options.DeadCode, string.Join(',', options.Production));

    public static Memory? Load(Options options)
    {
        try
        {
            return File.Exists(PathOf(options)) ? JsonSerializer.Deserialize<Memory>(File.ReadAllBytes(PathOf(options))) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(Options options)
    {
        var path = PathOf(options);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var draft = $"{path}.{Environment.ProcessId}";
        File.WriteAllBytes(draft, JsonSerializer.SerializeToUtf8Bytes(this));
        File.Move(draft, path, overwrite: true);
    }

    public static Dictionary<string, string> Snapshot(string root)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(root)]);
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo child)
                {
                    if (!SkippedFolders.Contains(child.Name) && (!child.Name.StartsWith('.') || child.Name == ".config") && child.LinkTarget is null) pending.Push(child);
                }
                else if (entry is FileInfo { Exists: true } file && !SkippedFiles.Contains(file.Extension))
                    files[Path.GetRelativePath(root, file.FullName)] = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
            }
        }
        return files;
    }

    /// <summary>The C# files edited since then, or null when anything else changed (a file came or went, a project or a setting moved).</summary>
    public List<string>? EditedSources(Dictionary<string, string> now)
    {
        if (now.Count != this.Files.Count) return null;
        var edited = new List<string>();
        foreach (var (file, stamp) in now)
        {
            if (!this.Files.TryGetValue(file, out var before)) return null;
            if (before == stamp) continue;
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return null;
            edited.Add(file);
        }
        return edited;
    }

    private static string PathOf(Options options)
    {
        var home = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } cache
            ? cache
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return Path.Combine(home, "dncheck", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(KeyOf(options))))[..32] + ".json");
    }

    private static string SdkPath()
    {
        var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var found = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(p => p.Length > 0).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists);
        return found is null ? "" : new FileInfo(found).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? found;
    }
}
