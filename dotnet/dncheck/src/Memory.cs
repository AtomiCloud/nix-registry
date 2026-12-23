using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DnCheck;

/// <summary>What the last build saw, and the answers given from it. The same state gives the same answers.</summary>
/// <param name="Run">The folder with that build's project files.</param>
/// <param name="Files">What the answers rest on. A file that changed while they were made keeps the state it had before.</param>
/// <param name="Taken">MSBuild cannot tell that a file with an older time has changed since.</param>
/// <param name="Answers">One per question: the options that change the findings.</param>
internal sealed record Memory(string Run, DateTime Taken, Scope Scope, Dictionary<string, string> Files, Dictionary<string, List<Finding>> Answers);

/// <summary>The user cache folder's part for one solution and configuration. One dncheck at a time may work on a folder tree.</summary>
internal sealed class Store : IDisposable
{
    private static readonly string Tool = typeof(Store).Assembly.ManifestModule.ModuleVersionId.ToString();

    private readonly string folder;
    private readonly string[] owner;
    private readonly FileStream turn;

    public Store(Options options)
    {
        var home = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } cache
            ? cache
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        home = Path.Combine(home, "dncheck");
        this.folder = Path.Combine(home, Name(string.Join('|', Tool, Sdk.BuiltWith, new FileInfo(Sdk.Dotnet).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Sdk.Dotnet, options.Root, options.Solution, options.Configuration)));
        Directory.CreateDirectory(this.folder);
        this.owner = [options.Root, Tool];
        this.turn = Wait(Path.Combine(home, Name(options.Root) + ".lock"));
    }

    /// <summary>What the builds write: every project's bin and obj.</summary>
    public string Output => Path.Combine(this.folder, "out");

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

    public void Save(Memory memory)
    {
        var draft = this.Place + ".new";
        File.WriteAllBytes(draft, JsonSerializer.SerializeToUtf8Bytes(memory));
        File.Move(draft, this.Place, overwrite: true);
        foreach (var old in Directory.EnumerateDirectories(this.folder).Where(d => d != memory.Run && d != this.Output)) Directory.Delete(old, recursive: true);
        File.WriteAllLines(Path.Combine(this.folder, "owner"), this.owner);
        foreach (var other in Directory.EnumerateDirectories(Path.GetDirectoryName(this.folder)!).Where(this.IsLeftOver)) Directory.Delete(other, recursive: true);
    }

    // Of a tree that is gone, or of another dncheck in this tree, which is ours alone for now.
    private bool IsLeftOver(string folder)
    {
        var file = Path.Combine(folder, "owner");
        return File.Exists(file) && File.ReadAllLines(file) is [var root, var tool] && (!Directory.Exists(root) || (root == this.owner[0] && tool != Tool));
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
