using System.Diagnostics.CodeAnalysis;

namespace Lib.ConstructorsCases;

public static class Make
{
    public static T One<T>() where T : new() => new();
}

public class Factory<T> where T : new()
{
    public T Give() => new();
}

public class Rows<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors)] T>
{
    public string Count => typeof(T).Name;
}

public class Constraint
{
    public Constraint() => this.Name = "a";

    public Constraint(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public Constraint(string name) => this.Name = name;

    internal Constraint(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class GenericClass
{
    public GenericClass() => this.Name = "a";

    public GenericClass(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public GenericClass(string name) => this.Name = name;

    internal GenericClass(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class Activated
{
    public Activated() => this.Name = "a";

    public Activated(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public Activated(string name) => this.Name = name;

    internal Activated(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class ActivatedByType
{
    public ActivatedByType() => this.Name = "a";

    public ActivatedByType(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public ActivatedByType(string name) => this.Name = name;

    internal ActivatedByType(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class ActivatedWithValue
{
    public ActivatedWithValue() => this.Name = "a";

    public ActivatedWithValue(int other) => this.Name = $"{other}";

    public ActivatedWithValue(string name) => this.Name = name;

    internal ActivatedWithValue(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class Marked
{
    public Marked() => this.Name = "a";

    public Marked(int other) => this.Name = $"{other}";

    public Marked(string name) => this.Name = name;

    internal Marked(long other) => this.Name = $"{other}";

    public string Name { get; }
}

public class FromJson
{
    public FromJson() => this.Name = "a";

    public FromJson(int other) => this.Name = $"{other}";

    public FromJson(string name) => this.Name = name;

    internal FromJson(long other) => this.Name = $"{other}";

    public string Name { get; }
}

public class Listed
{
    public Listed() => this.Name = "a"; // UnusedMember.Global

    public Listed(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public Listed(string name) => this.Name = name;

    internal Listed(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class Asked
{
    public Asked() => this.Name = "a"; // UnusedMember.Global

    public Asked(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public Asked(string name) => this.Name = name;

    internal Asked(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class ToJson
{
    public ToJson() => this.Name = "a"; // UnusedMember.Global

    public ToJson(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public ToJson(string name) => this.Name = name;

    internal ToJson(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public class ToJsonByType
{
    public ToJsonByType() => this.Name = "a";

    public ToJsonByType(int other) => this.Name = $"{other}";

    public ToJsonByType(string name) => this.Name = name;

    internal ToJsonByType(long other) => this.Name = $"{other}";

    public string Name { get; }
}

public class Nobody
{
    public Nobody() => this.Name = "a"; // UnusedMember.Global

    public Nobody(int other) => this.Name = $"{other}"; // UnusedMember.Global

    public Nobody(string name) => this.Name = name;

    internal Nobody(long other) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}

public abstract class Above
{
    protected Above() => this.Name = "a";

    protected Above(string name) => this.Name = name;

    public string Name { get; }
}

public class Below : Above
{
    public Below()
    {
    }

    public Below(string name) : base(name)
    {
    }
}

public class OnlyMade
{
    public OnlyMade() => this.Name = "a";

    public OnlyMade(int other = 1) => this.Name = $"{other}"; // UnusedMember.Global

    public string Name { get; }
}
