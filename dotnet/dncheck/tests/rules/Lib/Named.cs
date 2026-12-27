namespace Lib.NamedCases;

public class Names
{
    public int FieldOnlyNamed; // UnassignedField.Global

    private int fieldNamedAndWritten;

    private int fieldNamedAndRead; // UnassignedField.Local

    public event Action? EventNamed;

    public int Go(int onlyNamed, string alsoNamed)
    {
        var localNamed = 1;
        ArgumentNullException.ThrowIfNull(alsoNamed);
        this.fieldNamedAndWritten = 2;
        return (nameof(onlyNamed) + nameof(localNamed) + nameof(this.FieldOnlyNamed) + nameof(this.fieldNamedAndWritten) + nameof(this.fieldNamedAndRead) + nameof(this.EventNamed)).Length + this.fieldNamedAndRead;
    }
}

public class Up
{
    public virtual int GetterDead { get; set; } // UnusedAutoPropertyAccessor.Global

    public virtual int SetterDead { get; set; } // UnusedAutoPropertyAccessor.Global

    public virtual int SetterInChild { get; set; }

    public virtual int GetterInChild { get; set; } // UnusedMemberInSuper.Global

    public virtual int Bodies
    {
        get => 1; // UnusedMember.Global
        set => Console.WriteLine(value);
    }

    public virtual int BodiesInChild
    {
        get => 1;
        set => Console.WriteLine(value);
    }

    public abstract class Inner
    {
        public abstract int OnlyInChild { get; set; } // UnusedMemberInSuper.Global
    }
}

public class Down : Up
{
    public override int GetterDead { get; set; }

    public override int SetterDead { get; set; }

    public override int SetterInChild { get; set; }

    public override int GetterInChild { get; set; }

    public override int Bodies
    {
        get => 2;
        set => Console.WriteLine(value);
    }

    public override int BodiesInChild
    {
        get => 2;
        set => Console.WriteLine(value);
    }

    public class Real : Inner
    {
        public override int OnlyInChild { get; set; }
    }
}

public interface IName
{
    string Name { get; set; } // UnusedMember.Global

    int ThroughClass { get; set; } // UnusedMemberInSuper.Global

    int Explicit { get; set; } // UnusedMember.Global
}

public class Name1 : IName
{
    public string Name { get; set; } = "";

    public int ThroughClass
    {
        get => 1;
        set => Console.WriteLine(value);
    }

    int IName.Explicit { get; set; }
}

public delegate void Three(int a, int b, int c);

public class Lambdas
{
    public event EventHandler? Fired;

    public void Run()
    {
        this.Fired += (sender, e) => Console.WriteLine(1); // UnusedParameter.Local UnusedParameter.Local
        this.Fired += (sender2, e2) => Console.WriteLine(e2); // UnusedParameter.Local
        this.Fired += (sender3, e3) => Console.WriteLine(sender3); // UnusedParameter.Local
        this.Fired += delegate (object? sender4, EventArgs e4) { Console.WriteLine(1); }; // UnusedParameter.Local UnusedParameter.Local UnusedAnonymousMethodSignature
        EventHandler here = (sender5, e5) => Console.WriteLine(1); // UnusedParameter.Local UnusedParameter.Local
        here(null, EventArgs.Empty);
        Three three = (a, b, c) => Console.WriteLine(b); // UnusedParameter.Local UnusedParameter.Local
        three(1, 2, 3);
        Take((a1, b1, c1) => Console.WriteLine(b1)); // UnusedParameter.Local UnusedParameter.Local
        Take((a2, b2, c2) => Console.WriteLine(1)); // UnusedParameter.Local UnusedParameter.Local UnusedParameter.Local
        Take(delegate (int a3, int b3, int c3) { Console.WriteLine(b3); }); // UnusedParameter.Local UnusedParameter.Local
        Func<int, int> one = x1 => 1; // UnusedParameter.Local
        Console.WriteLine(one(1) + new[] { 1 }.Select((item, index) => index).Sum() + new[] { 1 }.Select((item2, index2) => item2).Sum()); // UnusedParameter.Local UnusedParameter.Local
        this.Fired?.Invoke(this, EventArgs.Empty);
    }

    private static void Take(Three three) => three(1, 2, 3);
}

public class Indexers
{
    public int this[int a, int b] => a; // UnusedParameter.Global

    public int this[string onlySetter]
    {
        get => 1;
        set => Console.WriteLine(onlySetter + value); // UnusedMember.Global
    }

    public static Indexers operator +(Indexers left, Indexers right) => left; // UnusedParameter.Global
}
