namespace Lib.DelegatesCases;

public delegate void Two(int a, int b);

public class Groups
{
    public event EventHandler? Fired;

    private readonly Two kept = Kept;

    public void Run()
    {
        this.Fired += Added;
        this.Fired += this.AddedByThis;
        this.Fired -= OnlyRemoved;
        Take(Given);
        Two local = Assigned;
        local(1, 2);
        this.kept(1, 2);
        new Thread(Threaded).Start();
        Both(1, 2);
        Take(Both);
        Console.WriteLine(new[] { 1 }.Select(Selected).Sum());
        Take(Inner);
        Inner2(1, 2);
        Take(Public);
        Take(Returned());
        var array = new Two[] { InArray };
        array[0](1, 2);
        this.Fired?.Invoke(this, EventArgs.Empty);
        void Inner(int a, int b) => Console.WriteLine(a);
        void Inner2(int a, int b) => Console.WriteLine(a); // UnusedParameter.Local
    }

    public static void Public(int a, int b) => Console.WriteLine(a);

    private static void Added(object? sender, EventArgs e) => Console.WriteLine(1);

    private void AddedByThis(object? sender, EventArgs e) => Console.WriteLine(this.kept);

    private static void OnlyRemoved(object? sender, EventArgs e) => Console.WriteLine(1);

    private static void Given(int a, int b) => Console.WriteLine(a);

    private static void Assigned(int a, int b) => Console.WriteLine(a);

    private static void Kept(int a, int b) => Console.WriteLine(a);

    private static void Threaded(object? state) => Console.WriteLine(1);

    private static void Both(int a, int b) => Console.WriteLine(a);

    private static int Selected(int item, int index) => index;

    private static Two Returned() => ReturnedOne;

    private static void ReturnedOne(int a, int b) => Console.WriteLine(a);

    private static void InArray(int a, int b) => Console.WriteLine(a);

    private static void Take(Two two) => two(1, 2);
}

public interface IOnly
{
    int Set { get; set; } // UnusedMember.Global

    int Get { get; set; } // UnusedMember.Global

    int SetThere { get; set; } // UnusedMemberInSuper.Global

    int GetThere { get; set; } // UnusedMemberInSuper.Global
}

public class Only : IOnly
{
    public int Set { get; set; }

    public int Get { get; set; }

    public int SetThere { get; set; }

    public int GetThere { get; set; }
}

public abstract class OnlyBase
{
    public abstract int SetThere { get; set; } // UnusedMemberInSuper.Global

    public abstract int GetThere { get; set; } // UnusedMemberInSuper.Global

    public abstract int ReadOnlyThere { get; } // UnusedMemberInSuper.Global
}

public class OnlyChild : OnlyBase
{
    public override int SetThere { get; set; }

    public override int GetThere { get; set; }

    public override int ReadOnlyThere => 1;
}
