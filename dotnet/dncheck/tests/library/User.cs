// In each pair a library reaches the first and not the second. A name that starts with Dead must be reported, and no other.
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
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
        var assembly = typeof(Used).Assembly;
        Scans.ApplyConfigurationsFromAssembly(assembly);
        Scans.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        return silent.GetHashCode();
    }
}
