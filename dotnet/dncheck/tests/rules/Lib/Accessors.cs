using System.Diagnostics;
using System.Runtime.Serialization;

namespace Lib.AccessorsCases;

public interface IWithBody
{
    int Area();

    int NeverCalled() => 1; // UnusedMember.Global

    int Called() => 2;

    int OnlyThroughClass() => 3; // UnusedMemberInSuper.Global

    int BodyProperty => 4; // UnusedMember.Global

    int BodyBoth // UnusedMember.Global
    {
        get => 5;
        set => Console.WriteLine(value);
    }

    static int StaticDead() => 6; // UnusedMember.Global
}

public class WithBody : IWithBody
{
    public int Area() => 1;

    public int OnlyThroughClass() => 7;
}

public class Accessors
{
    private int side = 1;

    public int SetDead
    {
        get => this.side;
        set => this.side = value; // UnusedMember.Global
    }

    public int GetDead
    {
        get => this.side; // UnusedMember.Global
        set => this.side = value;
    }

    public int Both
    {
        get => this.side;
        set => this.side = value;
    }

    public int Plus
    {
        get => this.side;
        set => this.side = value;
    }

    public int Times
    {
        get => this.side;
        set => this.side = value;
    }

    public int Count
    {
        get => this.side;
        set => this.side = value;
    }

    public int Coalesce
    {
        get => this.side;
        set => this.side = value;
    }

    public int InitDead
    {
        get => this.side;
        init => this.side = value; // UnusedMember.Global
    }

    public int PrivateSetDead
    {
        get => this.side;
        private set => this.side = value; // UnusedMember.Local
    }

    public int OnlyNamed
    {
        get => this.side;
        set => this.side = value;
    }

    public int this[int i]
    {
        get => i + this.side;
        set => this.side = value + i;
    }

    public int this[string s] // UnusedParameter.Global
    {
        get => 1;
        set => this.side = value; // UnusedMember.Global
    }

    public int this[string s, int t] => s.Length; // UnusedParameter.Global
}

public abstract class Basis
{
    public abstract int SetInBase { get; set; } // UnusedMember.Global

    public virtual int VirtualBody
    {
        get => 1;
        set => Console.WriteLine(value); // UnusedMember.Global
    }
}

public class Child : Basis
{
    public override int SetInBase
    {
        get => 1;
        set => Console.WriteLine(value);
    }
}

public class MarkAttribute : Attribute
{
    private int named;

    public int Named
    {
        get => this.named;
        set => this.named = value;
    }

    public int Auto { get; set; } // UnusedAutoPropertyAccessor.Global
}

[Mark(Named = 1, Auto = 2)]
public static class Loops
{
    public static int Run(int[] list, IAsyncEnumerable<int> later) // UnusedParameter.Global
    {
        var n = 0;
        foreach (var item in list) // UnusedVariable
        {
            n++;
        }

        foreach (int typed in list) n++; // UnusedVariable
        foreach (var (left, right) in new[] { (1, 2) }) n += left; // UnusedVariable
        foreach (var _ in list) n++;
        foreach (var used in list) n += used;
        n += Enumerable.Range(1, 2).Sum(delegate (int given) { return 1; }); // UnusedParameter.Local UnusedAnonymousMethodSignature
        n += Enumerable.Range(1, 2).Sum(delegate (int given2) { return given2; });
        n += Enumerable.Range(1, 2).Sum(delegate { return 1; });
        EventHandler handler = delegate (object? sender, EventArgs e) { Console.WriteLine(1); }; // UnusedParameter.Local UnusedParameter.Local UnusedAnonymousMethodSignature
        handler(null, EventArgs.Empty);
        return n + Local<int, string>(1) + (from x in list let unused = x select 1).Count();

        static T Local<T, TNever>(T value) => value; // UnusedTypeParameter
    }

    public static async Task<int> Later(IAsyncEnumerable<int> later)
    {
        var n = 0;
        await foreach (var one in later) n++; // UnusedVariable
        return n;
    }

    public static unsafe int Fixed(int[] list)
    {
        fixed (int* p = list) return 1; // UnusedVariable
    }
}

public static class Mapper
{
    public static int Map<T>(Exception e) => Map(e) + typeof(T).Name.Length;

    private static int Map(Exception e) => e.Message.Length;

    public static int Itself<T>(int deep, int never) => deep == 0 ? typeof(T).Name.Length : Itself<T>(deep - 1, never); // UnusedParameter.Global

    public static int Mapped(Exception e) => MapTwo<int>(e);

    private static int MapTwo<T>(Exception e) => typeof(T).Name.Length; // UnusedParameter.Local
}

public class Saved
{
    public int Total { get; private set; }

    [OnDeserialized]
    private void After(StreamingContext context) => this.Total = context.GetHashCode();

    [OnSerializing]
    internal void Before(StreamingContext context) => this.Total = 1;
}

[DebuggerTypeProxy(typeof(View))]
public class Money
{
    public int Cents { get; set; }

    private sealed class View(Money money)
    {
        public int Euros => money.Cents / 100;

        [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
        public int[] Items { get; } = [1];

        private int Hidden => 1;

        public int Method() => 1;
    }
}
