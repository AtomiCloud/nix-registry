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

    public static string Write(object value) => $"{value}";
}

public static class Finds
{
    public static void AddHandlers(params Assembly[] assemblies) => Console.WriteLine(assemblies.Length);
}
