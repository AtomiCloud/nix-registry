// In each pair a library reaches the first and not the second. A name that starts with Dead must be reported, and no other.
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Handlers;
using Library;

namespace Lib;

public record Sent(string Name, [property: JsonIgnore] string DeadHidden, List<Inner> Inners);

public record Inner(int Number);

public record Vague(string DeadUnclear);

public record Shown(string Text, Nested Nested);

public record Nested(int Depth);

public record Silent(string DeadUnread);

public record OwnText(string DeadIgnored)
{
    public override string ToString() => "fixed";
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public record Converted(string DeadUnknown);

public class DeadEntity;

public class EntityConfiguration : IEntityTypeConfiguration<DeadEntity>;

public class DeadWithoutConstructor(int size) : IEntityTypeConfiguration<DeadEntity>
{
    public int DeadSize { get; } = size;
}

public class EntityValidator : IValidator<DeadEntity>;

internal class DeadInternalValidator : IValidator<DeadEntity>;

// Nobody gives the library one of these, so it makes them.
public class Row
{
    public string? Name { get; set; }

    public List<Cell> Cells { get; set; } = [];

    public const int DeadConst = 1;

    public static int DeadStatic { get; set; }

    public int DeadMethod() => 1;
}

public class Cell
{
    public int Width;
}

public class Joined
{
    public int Left { get; set; }
}

public class ByType
{
    public int Number { get; set; }
}

public class Written
{
    public int Total { get; set; }
}

// It only passes these on.
public class DeadOutcome
{
    public int DeadSizeToo => 1;
}

public record Kept(int DeadKept);

public class Message;

public class Handler : IHandler<Message>
{
    public int Handle(Message message) => message.GetHashCode();
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct Four
{
    private int first;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Point
{
    public int X;
    private readonly int y;
}

[System.Diagnostics.DebuggerDisplay("{Debugged,nq} of {Limit()}")]
public class Watched
{
    public int Debugged => 1;

    public int DeadDebugged => 1;

    public int Limit() => 2;
}

public class Fixture;

public class Tests : IClassFixture<Fixture>
{
    public static IEnumerable<object[]> Cases => [];

    public static IEnumerable<object[]> DeadCases => [];

    [Fact]
    [MemberData("Cases")]
    public void Test() => Used.Run();
}

public static class Used
{
    public static int Run()
    {
        object unclear = new Vague("a");
        var converted = JsonSerializer.Serialize(new Converted("a"));
        var text = JsonSerializer.Serialize(new Sent("a", "b", [new Inner(1)])) + JsonSerializer.Serialize(unclear) + converted;
        Console.WriteLine($"{text} {new Shown("a", new Nested(1))} {new OwnText("a")}");
        var silent = new Silent("a");
        Console.WriteLine(Rows.Read<Row>("{}"));
        Console.WriteLine(Rows.Join<Joined, int>("", j => j.GetHashCode()));
        Console.WriteLine(Rows.Read("", typeof(ByType)));
        Console.WriteLine(Rows.Write(new Written { Total = 1 }));
        Console.WriteLine(Outcome<Kept>.Of(new Kept(1)).Map<DeadOutcome?>(_ => null));
        Finds.AddHandlers(typeof(Used).Assembly);
        Console.WriteLine(new Message());
        var four = default(Four);
        four[0] = 1;
        Console.WriteLine($"{four[0]} {default(Point)} {new Watched()}");
        var assembly = typeof(Used).Assembly;
        Scans.ApplyConfigurationsFromAssembly(assembly);
        Scans.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        return silent.GetHashCode();
    }
}
