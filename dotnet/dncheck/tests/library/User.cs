// In each pair a library reaches the first and not the second. A name that starts with Dead must be reported, and no other.
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Handlers;
using Library;
using Xunit;

[assembly: AssemblyFixture(typeof(Lib.World))]

namespace Lib;

public record Sent(string Name, [property: JsonIgnore] string DeadHidden, List<Inner> Inners);

public record Inner(int Number);

public record Vague(string DeadUnclear);

public record Shown(string Text, Nested Nested);

public record Nested(int Depth);

public record Silent(string DeadUnread);

public record Expected(int Number);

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

// Nobody gives the library one of these, so it makes them. It gives a Row back, so the Row and what is inside are ours to read.
public class Row
{
    public string? Name { get; set; }

    public string? DeadInRow { get; set; }

    public List<Cell> Cells { get; set; } = [];

    public const int DeadConst = 1;

    public static int DeadStatic { get; set; }

    public int DeadMethod() => 1;
}

public class Cell
{
    public int Width;

    public int DeadUnreadInCell { get; set; }
}

public class Listed
{
    public int Number { get; set; }

    public int DeadUnreadInList { get; set; }
}

public class InArray
{
    public int Number { get; set; }

    public int DeadUnreadInArray { get; set; }
}

// A library fills these too, but then it gets them back, and with them what is inside.
public class Order
{
    public int Number { get; set; }

    public List<Line> Lines { get; set; } = [];
}

public class Line
{
    public int Count { get; set; }
}

public class InBatch
{
    public int Number { get; set; }
}

public class ToJson
{
    public int Number { get; set; }
}

public class AsObject
{
    public int Number { get; set; }
}

// It comes out again, but who knows what was done with it.
public class Same
{
    public int InSame { get; set; }
}

// The library is only told of it, and may well show every property.
public class Told
{
    public int InTold { get; set; }

    public FromTold DeadFind() => Rows.Read<FromTold>("")!;
}

public class FromTold
{
    public int InShown { get; set; }
}

// A session can store what our code has changed. Nobody has changed the other one.
public class InSession
{
    public int Changed { get; set; }

    public int DeadUnchanged { get; set; }
}

// The library gives it to our code, and that does not look.
public class Joined
{
    public int DeadLeft { get; set; }
}

// The library is only told of it, and does not say what for.
public class Option
{
    public int Number { get; set; }

    public int InOption { get; set; }
}

// What the library makes of it can store one, too.
public class Stored
{
    public int Number { get; set; }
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

// The test framework makes a World and sets nothing in it.
public class World
{
    public List<Place> Places { get; } = [];

    public int DeadNeverSet { get; set; }
}

public class Place
{
    public int DeadNeverSetInside { get; set; }
}

public class Given
{
    public int DeadGiven { get; set; }
}

public class Asserted
{
    public int DeadAsserted { get; set; }
}

public class NotNull
{
    public int DeadNotNull { get; set; }
}

public class Compared
{
    public int Number { get; set; }
}

public class Tests : IClassFixture<Fixture>
{
    public static IEnumerable<object[]> Cases => [];

    public static IEnumerable<object[]> DeadCases => [];

    [Fact]
    [MemberData("Cases")]
    public void Test() => Used.Run();

    [Fact]
    [InlineData(typeof(Given))]
    public void TestOf(Type type)
    {
        var world = new World();
        world.Places.Add(new Place());
        Console.WriteLine(world.DeadNeverSet + world.Places[0].DeadNeverSetInside);
        Console.WriteLine($"{type}{Assert.IsType<Asserted>(new Asserted()).GetHashCode()}");
        Assert.NotNull(new NotNull { DeadNotNull = 1 });
        Assert.Equivalent(new Compared { Number = 1 }, new Compared { Number = 2 });
    }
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
        Console.WriteLine(Rows.Read<Filled>("")!.Text + new Filled("a").Text + Rows.Read<Unclear>("")!.Text + new DeadBeside("a").Text + new List<DeadBeside>().Count);
        var row = Rows.Read<Row>("{}")!;
        Console.WriteLine(row.Name + row.Cells[0].Width);
        Console.WriteLine(Rows.Read<List<Listed>>("")![0].Number + Rows.Read<InArray[]>("")![0].Number);
        Bus.Publish(Rows.Read<Order>("")!);
        Bus.PublishAll(Rows.Read<List<InBatch>>("")!);
        Console.WriteLine(JsonSerializer.Serialize(Rows.Read<ToJson>("")) + Rows.Write(Rows.Read<AsObject>("")!) + Bus.Same(Rows.Read<Same>("")!));
        Console.WriteLine(Rows.Join<Joined, int>("", j => j.GetHashCode()));
        Console.WriteLine(Rows.Read("", typeof(ByType)));
        Rows.Register<Option>("");
        Assert.Equal(new Expected(1), new Expected(2));
        Console.WriteLine(Schema.AddType<Told>(1));
        var watched = Rows.Read<InSession>("")!;
        watched.Changed = 1;
        Console.WriteLine(Rows.Table<Stored>("").GetHashCode() + Asked<Option>()!.Number);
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
        return silent is null ? 1 : 2;
    }

    private static T? Asked<T>() => default;
}

// The library makes one, and takes the constructor without parameters.
public class Filled
{
    public Filled() => this.Text = "a";

    public Filled(string text) => this.Text = text;

    public string Text { get; }
}

// Which of the two it takes cannot be told.
public class Unclear
{
    public Unclear() => this.Text = "a";

    public Unclear(int number) => this.Text = $"{number}";

    public string Text { get; }
}

public class DeadBeside
{
    public DeadBeside() => this.Text = "a";

    public DeadBeside(string text) => this.Text = text;

    public string Text { get; }
}
