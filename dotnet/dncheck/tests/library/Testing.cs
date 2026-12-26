// Stands in for xUnit 3. dncheck knows a test framework by its namespace.
namespace Xunit;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public class AssemblyFixtureAttribute(Type fixture) : Attribute
{
    public Type Fixture { get; } = fixture;
}

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public class InlineDataAttribute(params object[] data) : Attribute
{
    public object[] Data { get; } = data;
}

public static class Assert
{
    public static T IsType<T>(object value) => (T)value;

    public static void Equal<T>(T expected, T actual) => Console.WriteLine($"{expected}{actual}");

    public static void NotNull(object value) => ArgumentNullException.ThrowIfNull(value);

    public static void Equivalent(object expected, object actual) => Console.WriteLine($"{expected}{actual}");
}
