// What code of ours does with a T, or with an object, it does with what each caller gives. A name that starts with Dead must be reported, and no other.
using System.Reflection;
using System.Text.Json;

namespace Lib;

public class ByField { public int Number { get; set; } }

public class NotYet { public int DeadInNotYet { get; set; } }

public class Counted { public int DeadInCounted { get; set; } }

public class ByContract { public int Number { get; set; } public Held? Held { get; set; } }

public class Held { public int Number { get; set; } }

public class ByObject { public int Number { get; set; } }

public class InBody { public int Number { get; set; } }

public class InRecord { public int Number { get; set; } }

public class ByParams { public int Number { get; set; } }

public class ByColumns { public int Number { get; set; } }

public class ByType { public int Number { get; set; } }

public class KeyedByType { public int DeadInKeyed { get; set; } }

public class ByChain { public int Number { get; set; } }

public class ByGroup { public int Number { get; set; } }

public class InEnvelope { public int Number { get; set; } }

public class ByBase { public int Number { get; set; } }

public class Wrapped { public int DeadInWrapped { get; set; } }

public class Checked { public int DeadInChecked { get; set; } }

public class Loaded { public int Number { get; set; } public int DeadInLoaded { get; set; } public Deeper? Deeper { get; set; } }

public class Deeper { public int DeadInDeeper { get; set; } public Status? Status { get; set; } }

public record Same(int Number);

public record Equaled(int Number);

public record Text(int Number);

public record Untold(int DeadInUntold);

public enum Fruit { Apple, Pear }

public enum Colour { Red, Green }

public enum Size { Small, DeadBig }

public enum Planet { Mercury, Venus }

public enum Status { Open, Closed }

public enum Kind { Old, DeadNew }

public class ById : WithId { public int DeadBeside { get; set; } }

public class WithId { public int Id { get; set; } }

public interface IStore<T> { void Save(T item); }

public class JsonStore<T> : IStore<T>
{
    public string Last { get; private set; } = "";

    public void Save(T item) => this.Last = JsonSerializer.Serialize(item);
}

public class ListStore<T>
{
    private readonly List<T> rows = [];

    public void Add(T item) => this.rows.Add(item);

    public string Out() => JsonSerializer.Serialize(this.rows);
}

public class CountStore<T>
{
    private readonly List<T> rows = [];

    public int Add(T item)
    {
        this.rows.Add(item);
        return this.rows.Count;
    }
}

public abstract class Exporter<T>
{
    protected abstract T Next();

    public string Run() => JsonSerializer.Serialize(this.Next());
}

public class BaseExporter : Exporter<ByBase>
{
    protected override ByBase Next() => new() { Number = 1 };
}

public class Envelope<T> { public T? Data { get; set; } }

public class Body { public object? Content { get; set; } }

public record Sent(object Content);

public static class Own
{
    private static readonly Dictionary<Type, object?> Seen = [];

    public static string AsBody(object body) => JsonSerializer.Serialize(body, body.GetType());

    public static string Many(params object[] all) => JsonSerializer.Serialize(all);

    public static string Columns<T>(IEnumerable<T> rows)
    {
        var columns = typeof(T).GetProperties();
        return string.Join(',', rows.SelectMany(r => columns.Select(c => c.GetValue(r))));
    }

    public static int Fields(object row)
    {
        var type = row.GetType();
        return type.GetProperties(BindingFlags.Public).Count(p => p.GetValue(row) is not null);
    }

    public static object? IdOf<T>(T value) => typeof(T).GetProperty("Id")!.GetValue(value);

    public static bool Keep<T>(T value) => Seen.TryAdd(typeof(T), value);

    public static string First<T>(T value) => Second(value);

    public static string InEnvelope<T>(T value) => JsonSerializer.Serialize(new Envelope<T> { Data = value });

    public static T[] Wrap<T>(T value) => [value];

    public static T Checked<T>(T? value) => value ?? throw new InvalidOperationException();

    public static T Load<T>(string text) => JsonSerializer.Deserialize<T>(text)!;

    public static bool Same<T>(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);

    public static string Text<T>(T value) => $"<{value}>";

    public static T Parse<T>(string text) where T : struct, Enum => Enum.Parse<T>(text);

    private static string Second<T>(T value) => JsonSerializer.Serialize(new[] { value });
}

public static class Used
{
    public static int Run()
    {
        var list = new ListStore<ByField>();
        list.Add(new ByField { Number = 1 });
        IStore<ByContract> store = new JsonStore<ByContract>();
        store.Save(new ByContract { Number = 1, Held = new Held { Number = 1 } });
        var texts = new List<string>
        {
            list.Out(), new BaseExporter().Run(), Own.AsBody(new ByObject { Number = 1 }), JsonSerializer.Serialize(new Body { Content = new InBody { Number = 1 } }), JsonSerializer.Serialize(new Sent(new InRecord { Number = 1 })),
            Own.Many(new ByParams { Number = 1 }), Own.Columns([new ByColumns { Number = 1 }]), Own.First(new ByChain { Number = 1 }), Own.InEnvelope(new InEnvelope { Number = 1 }), Own.Text(new Text(1)),
        };
        texts.AddRange(new[] { new ByGroup { Number = 1 } }.Select(Own.First));
        texts.AddRange(new[] { "Apple" }.Select(Enum.Parse<Fruit>).Select(f => $"{(int)f}"));
        return texts.Count + new CountStore<Counted>().Add(new Counted { DeadInCounted = 1 }) + new JsonStore<NotYet>().Last.Length + new List<NotYet> { new() { DeadInNotYet = 1 } }.Count + Own.Fields(new ByType { Number = 1 })
            + Own.Wrap(new Wrapped { DeadInWrapped = 1 }).Length + (Own.Checked(new Checked { DeadInChecked = 1 }) is null ? 1 : 2) + Own.Load<Loaded>("{}").Number + (Own.Keep(new KeyedByType { DeadInKeyed = 1 }) ? 1 : 2)
            + (Own.Same(new Same(1), new Same(2)) ? 1 : 2) + (Equals(new Equaled(1), new Equaled(2)) ? 1 : 2) + (int)Own.Parse<Colour>("Red") + (int)Size.Small + Own.Wrap(new Untold(1)).Length + (Own.Load<Loaded>("{}").Deeper is { Status: null } ? 1 : 2)
            + (int)(Planet)texts.Count + (int)(Kind)0 + (int)Kind.Old + (Own.IdOf(new ById { Id = 1, DeadBeside = 1 }) is null ? 1 : 2);
    }
}
