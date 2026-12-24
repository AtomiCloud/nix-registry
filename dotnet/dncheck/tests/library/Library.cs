// Stands in for EF Core, FluentValidation and xUnit, which the tests cannot download. dncheck knows them by these names.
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

public static class Scans
{
    public static void ApplyConfigurationsFromAssembly(Assembly assembly, Func<Type, bool>? filter = null) => Console.WriteLine($"{assembly}{filter}");

    public static void AddValidatorsFromAssembly(Assembly assembly, bool includeInternalTypes = false) => Console.WriteLine($"{assembly}{includeInternalTypes}");
}
