namespace Lib.GivenCases;

public delegate void Two(int a, int b);

public interface IGiven
{
    void ThroughInterface(int a, int b);

    void CalledOnly(int a, int b); // UnusedParameter.Global
}

public class Given : IGiven
{
    public void ThroughInterface(int a, int b) => Console.WriteLine(a);

    public void CalledOnly(int a, int b) => Console.WriteLine(a);
}

public class Given2
{
    public virtual void ThroughBase(int a, int b) => Console.WriteLine(a);

    public virtual void OnlyChildGiven(int a, int b) => Console.WriteLine(a);
}

public class Given3 : Given2
{
    public override void ThroughBase(int a, int b) => Console.WriteLine(a);

    public override void OnlyChildGiven(int a, int b) => Console.WriteLine(a);
}

public static class Shapes
{
    private static readonly Dictionary<string, Two> Map = new() { ["a"] = InMap };

    public static unsafe void Run(bool yes)
    {
        Console.WriteLine(nameof(OnlyNamed));
        IGiven i = new Given();
        Take(i.ThroughInterface);
        i.CalledOnly(1, 2);
        Given2 g = new Given3();
        Take(g.ThroughBase);
        g.OnlyChildGiven(1, 2);
        Take(new Given3().OnlyChildGiven);
        Take(yes ? Left : Right);
        Take(new Two(Created));
        Take((Two)Cast);
        Take(yes switch { true => Switched, _ => Map["a"] });
        Take(Generic<int>);
        delegate*<int, int, void> p = &Pointed;
        p(1, 2);
        Two wrapped = (a, b) => Wrapped(a, b);
        wrapped(1, 2);
        Take("a".Extended);
        Both(1, 2);
        Both(delegate { });
        Take("a".Twice);
        Two maybe = null!;
        maybe += Maybe;
        maybe?.Invoke(1, 2);
        Console.WriteLine(Recursive(1, 2));
    }

    private static void OnlyNamed(int a) => Console.WriteLine(1); // UnusedParameter.Local

    private static void InMap(int a, int b) => Console.WriteLine(a);

    private static void Left(int a, int b) => Console.WriteLine(a);

    private static void Right(int a, int b) => Console.WriteLine(a);

    private static void Created(int a, int b) => Console.WriteLine(a);

    private static void Cast(int a, int b) => Console.WriteLine(a);

    private static void Switched(int a, int b) => Console.WriteLine(a);

    private static void Generic<T>(int a, int b) => Console.WriteLine(a); // UnusedTypeParameter

    private static void Pointed(int a, int b) => Console.WriteLine(a);

    private static void Wrapped(int a, int b) => Console.WriteLine(a); // UnusedParameter.Local

    private static void Maybe(int a, int b) => Console.WriteLine(a);

    private static void Both(int a, int b) => Console.WriteLine(a); // UnusedParameter.Local

    private static void Both(Two two) => Take(two);

    private static int Recursive(int a, int b) => a == 0 ? 0 : Recursive(a - 1, b); // UnusedParameter.Local

    private static void Extended(this string self, int a, int b) => Console.WriteLine(a);

    private static void Twice(this string self, int a, int b) => Console.WriteLine(self);


    private static void Take(Two two) => two(1, 2);
}
