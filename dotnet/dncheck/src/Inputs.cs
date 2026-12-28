using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DnCheck;

/// <summary>
/// What a project gives the compiler now, by the command line that MSBuild makes: every word of it, and the content of every file that it names.
/// Facts count only as long as this is what they were made from. MSBuild itself goes by dates, and a file can come with an old one.
/// </summary>
internal sealed class Inputs
{
    // What the compiler writes.
    private static readonly HashSet<string> Outputs = new(StringComparer.OrdinalIgnoreCase) { "out", "refout", "pdb", "doc", "errorlog", "generatedfilesout", "touchedfiles" };

    private static readonly ConcurrentDictionary<(string How, string Path), string> Sums = new();

    private readonly HashSet<string> files = new(StringComparer.Ordinal);
    private readonly List<string> folders;
    private readonly string? generated;

    // A `*` can find a new file at any time.
    private readonly bool hasPattern;

    private Inputs(string folder, IEnumerable<string> arguments)
    {
        this.folders = [folder];
        var named = new List<string>();
        var left = new Queue<string>(arguments);
        while (left.TryDequeue(out var argument))
        {
            argument = argument.Replace("\"", "");
            if (argument.StartsWith('@'))
            {
                foreach (var file in this.Find(argument[1..])) foreach (var one in Words(File.ReadAllText(file))) left.Enqueue(one);
                continue;
            }
            if (Regex.Match(argument, @"^[/-](\w+)[+-]?:(.*)$", RegexOptions.Singleline) is { Success: true } option && !File.Exists(argument))
            {
                var (name, value) = (option.Groups[1].Value.ToLowerInvariant(), option.Groups[2].Value);
                if (name == "generatedfilesout") this.generated = Path.GetFullPath(value, folder);
                if (Outputs.Contains(name)) continue;
                if (name is "lib" or "libpath" or "libpaths") this.folders.AddRange(value.Split(',', ';').Select(f => Path.GetFullPath(f, folder)));
                // `alias=file`, `file,name,public`, `file;file`: whatever is a file counts as one.
                named.AddRange(value.Split(',', ';').Append(value).Concat(value.Split(',', ';').Select(v => v[(v.IndexOf('=') + 1)..])).Distinct());
                if (name == "ruleset") foreach (var file in this.Find(value)) this.RuleSet(file);
                this.hasPattern |= name is "recurse" or "additionalfile" && value.AsSpan().ContainsAny('*', '?');
            }
            else
            {
                named.Add(argument);
                this.hasPattern |= !argument.StartsWith('-') && argument.AsSpan().ContainsAny('*', '?');
            }
        }
        // Now that every folder is known in which the compiler looks for a library.
        foreach (var name in named) this.Find(name);
    }

    /// <summary>Why these facts do not belong to what is there now. Null when they do.</summary>
    /// <param name="record">What the build said about the project.</param>
    /// <param name="facts">The facts as they lie on the disk, and read.</param>
    /// <param name="compiled">Whether this very build made the facts.</param>
    /// <param name="passed">Whether this build passed, to its end. Only then its facts count from now on.</param>
    public static string? Difference(ILookup<string, string> record, byte[] facts, Sheet sheet, bool compiled, bool passed)
    {
        var project = record["project"].First();
        var inputs = new Inputs(Path.GetDirectoryName(project)!, record["argument"]);
        // What the compiler really read: a source by its content, a library by the number that each version of it has.
        var own = Path.GetDirectoryName(record["facts"].First()) + Path.DirectorySeparatorChar;
        foreach (var (how, path, sum) in sheet.Read)
        {
            if (how.StartsWith("SHA", StringComparison.Ordinal) && !inputs.files.Contains(path))
            {
                // What a source generator makes has a name here, and perhaps a file, but nobody gives it to the compiler.
                if (path.StartsWith(own, StringComparison.Ordinal) || path.StartsWith(inputs.generated ?? own, StringComparison.Ordinal) || !File.Exists(path)) continue;
                if (!inputs.hasPattern) return $"{path}, which the command line does not name";
            }
            if (Sum(how, path) != sum) return path;
        }
        // Everything else has no such mark, so nobody may have touched it since the compiler began.
        var start = new DateTime(long.Parse(record["start"].First()), DateTimeKind.Utc);
        var sources = sheet.Read.Where(r => r.How.StartsWith("SHA", StringComparison.Ordinal)).Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
        var all = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', record["argument"].Append(record["late"].First()).Append(record["sdk"].First()).Append(Sum(Content, record["facts"].First() + ".given"))
            .Concat(inputs.files.Order(StringComparer.Ordinal).Select(f => $"{f}|{Sum(Content, f)}")).Append(Convert.ToHexString(SHA256.HashData(facts)))))));
        var of = record["facts"].First() + ".of";
        if (compiled)
        {
            if (inputs.files.FirstOrDefault(f => !sources.Contains(f) && File.GetLastWriteTimeUtc(f) > start) is { } touched) return touched;
            if (passed) File.WriteAllText(of, all);
            return null;
        }
        return inputs.hasPattern ? "a pattern in its response file" : File.Exists(of) && File.ReadAllText(of) == all ? null : "something that it gives the compiler";
    }

    /// <summary>Why a project that left no facts may have code all the same. Null for one for files or scripts, that compiles nothing and so uses nothing.</summary>
    /// <param name="record">What the build said about the project.</param>
    /// <param name="everything">The project with all that it imports, as one text.</param>
    public static string? Code(ILookup<string, string> record, Func<string> everything)
    {
        var inputs = new Inputs(Path.GetDirectoryName(record["project"].First())!, record["argument"]);
        var own = Path.GetDirectoryName(record["facts"].First())!;
        if (inputs.hasPattern) return "it left no facts, and it gives the compiler a pattern";
        if (inputs.files.FirstOrDefault(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !f.StartsWith(own + Path.DirectorySeparatorChar, StringComparison.Ordinal)) is { } source) return $"it left no facts, and it has {source}";
        if (!CompilesNothing(everything())) return "it compiles in a step of its own, and dncheck does not see what";
        // A step can start a compiler in any way, and then this is what shows it.
        var (folder, name) = record["output"].First().Split('|') is [var f1, var n] ? (f1, n) : ("", "");
        var built = Below(own).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".dll" or ".exe" or ".netmodule").Concat(name.Length > 0 ? Below(folder).Where(f => Path.GetFileName(f) == name) : []).Concat(record["target"].Where(File.Exists));
        return built.FirstOrDefault() is { } assembly ? $"it left no facts, but there is {assembly}. Is that from before, and the project has no code any more? Then please delete it." : null;
    }

    private static IEnumerable<string> Below(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories) : [];

    // The last target of a name is the one that runs. These hold a compiler in the SDK itself, the first for code and the others for a preview of XAML and for texts.
    private static readonly string[] OfTheSdk = ["CoreCompile", "XamlPreCompile", "CoreGenerateSatelliteAssemblies"];

    private static bool CompilesNothing(string everything)
    {
        XDocument all;
        try
        {
            all = XDocument.Parse(everything);
        }
        catch (XmlException)
        {
            return false;
        }
        static string? Target(XElement e) => (string?)e.AncestorsAndSelf().FirstOrDefault(a => a.Name.LocalName == "Target")?.Attribute("Name");
        return all.Descendants().LastOrDefault(e => e.Name.LocalName == "Target" && "CoreCompile".Equals(Target(e), StringComparison.OrdinalIgnoreCase)) is { } step
            // Microsoft.Build.NoTargets calls what others have asked for after a compile.
            && step.Elements().All(e => e.Name.LocalName == "CallTarget" && (string?)e.Attribute("Targets") == "$(TargetsTriggeredByCompilation)")
            && all.Descendants().Where(e => e.Name.LocalName.Split('.')[^1].Equals("Csc", StringComparison.OrdinalIgnoreCase)).All(e => OfTheSdk.Contains(Target(e), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Whether MSBuild itself makes errors of warnings that neither the compiler nor NuGet gives. All others give theirs only when they have something to do.</summary>
    public static bool IsStrict(ILookup<string, string> record) => record["late"].First().Split('|') is not [var all, var some, ..] || all.Trim().ToLowerInvariant() is not ("" or "false")
        || some.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries).Any(code => !Regex.IsMatch(code, "^(nullable|(CS|CA|IDE|SYSLIB|NU)[0-9]+)$", RegexOptions.IgnoreCase));

    /// <summary>The same for the Directory.Build.rsp that MSBuild takes for itself, and the files that it names.</summary>
    /// <param name="start">Where it looks first: beside the solution.</param>
    public static bool IsStrict(string start)
    {
        for (var folder = start; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var file = Path.Combine(folder, "Directory.Build.rsp");
            // A name with a variable in it is not looked up, so what it says is unknown.
            if (File.Exists(file)) return new Inputs(start, ["@" + file]).files.Any(f => Regex.IsMatch(File.ReadAllText(f), "[-/](warnaserror|err)\\b|@.*%", RegexOptions.IgnoreCase));
        }
        return false;
    }

    /// <summary>The content of a file, once for all projects that have it.</summary>
    public const string Content = "SHA256";

    private static string Sum(string how, string path) => Sums.GetOrAdd((how, path), static key =>
    {
        if (!File.Exists(key.Path)) return "";
        using var file = File.OpenRead(key.Path);
        if (key.How == "SHA1") return Convert.ToHexString(SHA1.HashData(file));
        if (key.How is not Sheet.Version) return Convert.ToHexString(SHA256.HashData(file));
        using var library = new PEReader(file);
        var reader = library.GetMetadataReader();
        return reader.GetGuid(reader.GetModuleDefinition().Mvid).ToString();
    });

    /// <summary>Files are read again in the next build.</summary>
    public static void Forget() => Sums.Clear();

    private List<string> Find(string name)
    {
        var found = name.Length == 0 || name.Contains('\0') ? [] : this.folders.Select(f => Path.GetFullPath(name, f)).Where(File.Exists).Distinct(StringComparer.Ordinal).ToList();
        this.files.UnionWith(found);
        return found;
    }

    // One set of rules can include another.
    private void RuleSet(string file)
    {
        foreach (Match include in Regex.Matches(File.ReadAllText(file), "<Include[^>]*\\sPath\\s*=\\s*[\"']([^\"']+)"))
        {
            var inner = Path.GetFullPath(include.Groups[1].Value.Replace('\\', '/'), Path.GetDirectoryName(file)!);
            if (File.Exists(inner) && this.files.Add(inner)) this.RuleSet(inner);
        }
    }

    // As in a shell, and `#` begins a comment.
    private static IEnumerable<string> Words(string text) => text.Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith('#')).SelectMany(l => Regex.Matches(l, "(?:\"[^\"]*\"|\\S)+").Select(m => m.Value));
}
