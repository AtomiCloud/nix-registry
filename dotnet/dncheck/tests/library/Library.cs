// Stands in for EF Core, FluentValidation, Autofac, Scrutor and xUnit, which the tests cannot download. dncheck knows them by these names.
using System.Reflection;

namespace Library;

public interface IEntityTypeConfiguration<T>;

public interface IValidator<T>;

public interface IClassFixture<T>;

[AttributeUsage(AttributeTargets.Method)]
public class FactAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method)]
public class MemberDataAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

// It has the name of the one in .NET, and is another.
public class MethodInfo
{
    public object? Invoke(object? one, object[] parameters) => parameters.Length > 0 ? one : null;
}

public static class Scans
{
    public static void ApplyConfigurationsFromAssembly(Assembly assembly, Func<Type, bool>? filter = null) => Console.WriteLine($"{assembly}{filter}");

    public static void RegisterAssemblyTypes(params Assembly[] assemblies) => Console.WriteLine(assemblies.Length);

    public static void FromAssemblyOf<T>() => Console.WriteLine(typeof(T));

    public static void AddValidatorsFromAssembly(Assembly assembly, bool includeInternalTypes = false) => Console.WriteLine($"{assembly}{includeInternalTypes}");
}
