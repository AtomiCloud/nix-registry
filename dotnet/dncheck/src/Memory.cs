using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DnCheck;

/// <summary>What the last build saw, and the answers given from it. The same state gives the same answers.</summary>
/// <param name="Run">The folder with that build's project files.</param>
/// <param name="Files">What the answers rest on. A file that changed while they were made keeps the state it had before.</param>
/// <param name="Taken">MSBuild cannot tell that a file with an older time has changed since.</param>
/// <param name="Answers">One per question: the options that change the findings.</param>
/// <param name="Warnings">What the compiler warned of, as a build prints it.</param>
internal sealed record Memory(string Run, DateTime Taken, Scope Scope, Dictionary<string, string> Files, Dictionary<string, List<Finding>> Answers, List<string> Warnings);

/// <summary>The user cache folder's part for one solution and configuration. One dncheck at a time may work on a folder tree.</summary>
internal sealed class Store : IDisposable
{
    private static readonly string Self = typeof(Store).Assembly.ManifestModule.ModuleVersionId.ToString();

    // Enough for some branches to go back and forth between.
    private const int Kept = 12;

    private readonly string folder;
    private readonly string[] owner;
    private readonly FileStream turn;

    public Store(Options options)
    {
        // One spelling everywhere: Windows also knows a folder by a short name, and by either slash.
        var home = Path.GetFullPath(Path.Combine(Home(), "dncheck"));
        Directory.CreateDirectory(home);
        home = Path.GetFullPath(home);
        this.folder = Path.Combine(home, Name(string.Join('|', Self, Sdk.BuiltWith, new FileInfo(Sdk.Dotnet).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Sdk.Dotnet, options.Root, options.Solution, string.Join(',', options.Configurations))));
        this.Root = options.Root;
        Directory.CreateDirectory(this.Sheets);
        this.owner = [options.Root, Self];
        this.turn = Wait(Path.Combine(home, Name(options.Root) + ".lock"));
        // A dncheck that was killed can leave its build running.
        Wait(this.Busy).Dispose();
        if (File.Exists(this.Unfinished)) this.Forget();
        this.WasUsed = File.Exists(this.Place) || Directory.EnumerateFileSystemEntries(this.Sheets).Any();
    }

    /// <summary>Whether there was anything to remember when this started.</summary>
    public bool WasUsed { get; }

    private static string Home()
    {
        if (Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } cache) return cache;
        if (OperatingSystem.IsWindows()) return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsMacOS() ? "Library/Caches" : ".cache");
    }

    public string Root { get; }

    /// <summary>What the builds write: every project's bin and obj.</summary>
    public string Output => Path.Combine(this.folder, "out");

    /// <summary>There while a build, and all that follows it, is not done.</summary>
    public string Unfinished => Path.Combine(this.folder, "unfinished");

    /// <summary>Held by a running build.</summary>
    public string Busy => Path.Combine(this.folder, "busy");

    /// <summary>Makes the next build start from nothing.</summary>
    public void Forget()
    {
        if (Directory.Exists(this.Output)) Directory.Delete(this.Output, recursive: true);
    }

    /// <summary>Forgets everything about this solution.</summary>
    public void Clear()
    {
        foreach (var file in Directory.EnumerateFiles(this.folder)) File.Delete(file);
        foreach (var other in Directory.EnumerateDirectories(this.folder).Where(d => d != this.Sheets)) Directory.Delete(other, recursive: true);
        foreach (var file in Directory.EnumerateFiles(this.Sheets)) File.Delete(file);
        foreach (var tool in Directory.EnumerateDirectories(this.Sheets))
        {
            try
            {
                Directory.Delete(tool, recursive: true);
            }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
            {
                // The process that asked for this still has the generator loaded, so it is not what was wrong.
            }
        }
    }

    private string Sheets => Path.Combine(this.folder, "sheets");

    /// <summary>The sheet of this name, if it is there.</summary>
    public string Sheet(string name) => Path.Combine(this.Sheets, name + ".sheet");

    /// <summary>What other projects see of an assembly, named after its content.</summary>
    public string Assembly(string name) => Path.Combine(this.Sheets, name);

    /// <summary>A generator of this solution. In a folder of its own, because it is loaded from there.</summary>
    public string Tool(string name, string assembly) => Path.Combine(this.Sheets, name, assembly);

    public bool Holds(string file) => Paths.IsUnder(file, this.Sheets);

    public string Keep(MemoryStream face, string assembly)
    {
        var name = $"{Stamps.Hash(face.ToArray())}.{assembly}";
        if (!File.Exists(this.Assembly(name))) Write(this.Assembly(name), face);
        return name;
    }

    public static void Write(string path, MemoryStream content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var draft = $"{path}.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}";
        File.WriteAllBytes(draft, content.ToArray());
        File.Move(draft, path, overwrite: true);
    }

    public string NewRun() => Path.Combine(this.folder, Guid.NewGuid().ToString("n"));

    public Memory? Load()
    {
        try
        {
            var memory = JsonSerializer.Deserialize<Memory>(File.ReadAllBytes(this.Place));
            return Directory.Exists(memory?.Run) ? memory with { Scope = memory.Scope.Restored() } : null;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
    }

    /// <param name="used">What this answer was made from.</param>
    /// <param name="projects">How many projects there are.</param>
    public void Save(Memory memory, IEnumerable<string> used, int projects)
    {
        foreach (var file in used.Where(File.Exists)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
        foreach (var kind in new DirectoryInfo(this.Sheets).EnumerateFileSystemInfos().GroupBy(f => f.Extension))
        {
            foreach (var old in kind.OrderByDescending(f => f.LastWriteTimeUtc).Skip(Kept * projects))
            {
                if (old is DirectoryInfo tool) tool.Delete(recursive: true);
                else old.Delete();
            }
        }
        var draft = this.Place + ".new";
        File.WriteAllBytes(draft, JsonSerializer.SerializeToUtf8Bytes(memory));
        File.Move(draft, this.Place, overwrite: true);
        File.Delete(this.Unfinished);
        foreach (var old in Directory.EnumerateDirectories(this.folder).Where(d => d != memory.Run && d != this.Sheets && d != this.Output)) Directory.Delete(old, recursive: true);
        File.WriteAllLines(Path.Combine(this.folder, "owner"), this.owner);
        foreach (var other in Directory.EnumerateDirectories(Path.GetDirectoryName(this.folder)!))
        {
            try
            {
                if (this.IsLeftOver(other)) Directory.Delete(other, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another dncheck is busy with it. The answer is there already, and a later run tidies up.
            }
        }
    }

    // Of a tree that is gone, or of another dncheck in this tree, which is ours alone for now.
    private bool IsLeftOver(string folder)
    {
        var file = Path.Combine(folder, "owner");
        if (!File.Exists(file)) return false;
        // Shared, so that the other one can write it meanwhile.
        using var content = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return content.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is [var root, var tool] && (!Directory.Exists(root) || (root == this.owner[0] && tool != Self));
    }

    public void Dispose() => this.turn.Dispose();

    private string Place => Path.Combine(this.folder, "memory.json");

    private static FileStream Wait(string path)
    {
        for (var waited = false; ; waited = true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (File.Exists(path))
            {
                if (!waited) Console.Error.WriteLine("⏳ Another dncheck is working on this folder.");
                Thread.Sleep(100);
            }
        }
    }

    private static string Name(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
}
