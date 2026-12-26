using System.Diagnostics;

namespace Lib.OverriddenCases;

public interface IProps
{
    int GetOnlyUsed { get; set; } // UnusedMember.Global

    int SetOnlyUsed { get; set; } // UnusedMember.Global

    int SetOnlyInClass { get; set; } // UnusedMemberInSuper.Global

    int NoneUsed { get; set; } // UnusedMember.Global

    int this[int i] { get; set; } // UnusedMember.Global UnusedParameter.Global
}

public class Props : IProps
{
    public int GetOnlyUsed { get; set; }

    public int SetOnlyUsed { get; set; }

    public int SetOnlyInClass { get; set; }

    public int NoneUsed { get; set; }

    public int this[int i]
    {
        get => 1;
        set => Console.WriteLine(value);
    }
}

public abstract class Up
{
    public abstract int AbstractGet { get; set; } // UnusedMember.Global

    public virtual int AutoVirtual { get; set; } // UnusedAutoPropertyAccessor.Global

    public virtual int AutoVirtual2 { get; set; } // UnusedAutoPropertyAccessor.Global

    public abstract int this[string deadIndex] { get; } // UnusedParameter.Global

    public virtual int this[long half] => (int)half;
}

public class Down : Up
{
    public override int AbstractGet { get; set; }

    public override int AutoVirtual { get; set; }

    public override int AutoVirtual2
    {
        get => 1;
        set => Console.WriteLine(value);
    }

    public override int this[string deadIndex] => 1;

    public override int this[long half] => 1;
}

public class Named
{
    private int a;

    public int NameAndGet
    {
        get => this.a;
        set => this.a = value;
    }

    public int AutoOnlyName { get; set; }

    public int AutoNameAndGet { get; set; }

    public int DeadIndexer => 1; // UnusedMember.Global

    public int this[int alsoDead] => 1; // UnusedParameter.Global
}

public class FieldAttribute : Attribute
{
    public int Given; // NotAccessedField.Global

    public int Backed
    {
        get => 1;
        set => Console.WriteLine(value);
    }
}

[Field(Given = 1, Backed = 2)]
public class Filled
{
    private int a;

    public int FromJson
    {
        get => this.a;
        set => this.a = value;
    }

    public int NeverMine
    {
        get => this.a;
        set => this.a = value;
    }

    public int Written
    {
        get => this.a;
        set => this.a = value;
    }

    public int Pattern
    {
        get => this.a;
        set => this.a = value;
    }

    public (int, int) Tuple
    {
        get => (1, 2);
        set => Console.WriteLine(value);
    }

    public int With
    {
        get => 1;
        init => Console.WriteLine(value);
    }
}

public record Rec
{
    public int InWith
    {
        get => 1;
        init => Console.WriteLine(value);
    }

    public int Lazy => 1;
}

public class ShownByAttribute
{
    public int One { get; set; } // UnusedAutoPropertyAccessor.Global
}

[DebuggerDisplay("{Shown} {Deep.Count}")]
public class Display
{
    public int Shown => 1;

    public List<int> Deep => [];

    public int NotShown => 1; // UnusedMember.Global
}

public static class Handlers
{
    public static event EventHandler? Fired;

    public static event EventHandler Custom
    {
        add => Console.WriteLine(1);
        remove => Console.WriteLine(value);
    }

    public static void Hook()
    {
        Fired += (sender, e) => Console.WriteLine(1); // UnusedParameter.Local UnusedParameter.Local
        Fired += delegate (object? sender, EventArgs e) { Console.WriteLine(e); }; // UnusedParameter.Local
        Fired?.Invoke(null, EventArgs.Empty);
        Fired -= Handle;
    }

    private static void Handle(object? sender, EventArgs e) => Console.WriteLine(2);

    public static int Nested(List<List<int>> all)
    {
        foreach (var outer in all)
        {
            foreach (var inner in outer) Console.WriteLine(1); // UnusedVariable
        }

        foreach (var (key, value) in new Dictionary<int, int>()) Console.WriteLine(key); // UnusedVariable
        using (var reader = new StringReader("")) { Console.WriteLine(1); } // UnusedVariable
        for (int i = 0, j = 1; i < 2; i++) { } // NotAccessedVariable
        Func<int, Func<int, int>> curry = x => y => y; // UnusedParameter.Local
        Func<int, int> old = delegate (int x) { return x; };
        T Inner<T>() where T : new() => new();
        void Constraint<T, TOnlyConstraint>(T value) where T : List<TOnlyConstraint> => Console.WriteLine(value);
        Constraint<List<int>, int>([]);
        return curry(1)(2) + old(1) + Inner<int>();
    }
}

public interface IGen<T>
{
    T Make();

    static abstract int Count { get; set; } // UnusedMember.Global

    static virtual int Virtual() => 1; // UnusedMember.Global
}

public class Gen : IGen<int>
{
    public int Make() => 1;

    public static int Count { get; set; }
}
