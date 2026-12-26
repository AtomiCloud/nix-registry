// Stands in for any package, such as Dapper, MediatR or Newtonsoft.Json. dncheck knows nothing of it but its signatures.
using System.Reflection;

namespace Handlers;

public interface IHandler<T>
{
    int Handle(T message);
}

public class Outcome<T>
{
    public static Outcome<T> Of(T value) => new();

    public Outcome<K> Map<K>(Func<T, K> change) => new();
}

public static class Rows
{
    public static T? Read<T>(string text) => default;

    public static IEnumerable<K> Join<T, K>(string text, Func<T, K> change) => [];

    public static object? Read(string text, Type type) => type;

    public static void Register<T>(string key) => Console.WriteLine(key);

    public static Outcome<T> Table<T>(string name) => new();

    public static string Write(object value) => $"{value}";
}

public class Letter<T>
{
    public T? Value { get; set; }
}

public class Bulk<T>
{
    public List<T>? Items { get; set; }
}

public class Shelf<T>
{
    public void Put(T value) => Console.WriteLine(value);
}

public static class Later
{
    public static Task<Dictionary<string, T>> Map<T>(string text) => Task.FromResult(new Dictionary<string, T>());

    public static bool TryRead<T>(string text, out T value) => (value = default!) is null;
}

public static class Schema
{
    public static int AddType<T>(int builder) => builder;
}

public static class Bus
{
    public static void Publish<T>(T message) => Console.WriteLine(message);

    public static void PublishAll<T>(IEnumerable<T> messages) => Console.WriteLine(messages);

    public static T Same<T>(T value) => value;
}

public static class Finds
{
    public static void AddHandlers(params Assembly[] assemblies) => Console.WriteLine(assemblies.Length);
}
