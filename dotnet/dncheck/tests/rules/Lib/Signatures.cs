namespace Lib.SignaturesCases;

public delegate void Out(out int a);

public delegate void ByRef(ref int a);

public delegate int Two(int a, string b);

public class Holder(Action<int> action)
{
    public void Run() => action(1);
}

public static class Signatures
{
    private static event EventHandler? Fired;

    private static void Take(Action<int> action) => action(1);

    /* Without the list either of the two would fit. */
    private static void Over(Action<int> action) => action(1);

    private static void Over(Action<string> action) => action("");

    private static void Any(Delegate d) => Console.WriteLine(d);

    private static T Infer<T>(Action<T> action, T value)
    {
        action(value);
        return value;
    }

    private static T Only<T>(Action<T> action)
    {
        action(default!);
        return default!;
    }

    public static void Run(bool yes)
    {
        Take(delegate (int a1) { Console.WriteLine(1); }); // UnusedParameter.Local UnusedAnonymousMethodSignature
        Take(delegate (int a2) { Console.WriteLine(a2); });
        Take(delegate { Console.WriteLine(1); });
        Take(delegate (int _) { Console.WriteLine(1); }); // UnusedAnonymousMethodSignature
        Take((delegate (int a3) { Console.WriteLine(1); })); // UnusedParameter.Local UnusedAnonymousMethodSignature
        Take(yes ? delegate (int a4) { Console.WriteLine(1); } : null!); // UnusedParameter.Local UnusedAnonymousMethodSignature
        Two two = delegate (int a5, string b5) { return 1; }; // UnusedParameter.Local UnusedParameter.Local UnusedAnonymousMethodSignature
        Two half = delegate (int a6, string b6) { return a6; }; // UnusedParameter.Local
        Out o = delegate (out int a7) { a7 = 1; };
        ByRef r = delegate (ref int a8) { Console.WriteLine(1); }; // UnusedParameter.Local UnusedAnonymousMethodSignature
        Fired += delegate (object? sender, EventArgs e) { Console.WriteLine(1); }; // UnusedParameter.Local UnusedParameter.Local UnusedAnonymousMethodSignature
        Over(delegate (int a9) { Console.WriteLine(1); }); // UnusedParameter.Local
        Over(delegate (string a10) { Console.WriteLine(1); }); // UnusedParameter.Local
        Any(delegate (int a11) { Console.WriteLine(1); }); // UnusedParameter.Local
        var v = delegate (int a12) { Console.WriteLine(1); }; // UnusedParameter.Local
        var cast = (Action<int>)delegate (int a13) { Console.WriteLine(1); }; // UnusedParameter.Local UnusedAnonymousMethodSignature
        Action none = delegate () { Console.WriteLine(1); }; // UnusedAnonymousMethodSignature
        Take(delegate (int a14) { Take(delegate (int a15) { Console.WriteLine(a14); }); }); // UnusedParameter.Local UnusedAnonymousMethodSignature
        Func<int, int> fixedOne = static delegate (int a16) { return 1; }; // UnusedParameter.Local UnusedAnonymousMethodSignature
        Action<int> arm = yes switch { true => delegate (int b1) { Console.WriteLine(1); }, _ => null! }; // UnusedParameter.Local UnusedAnonymousMethodSignature
        var many = new[] { delegate (int b3) { Console.WriteLine(1); } }; // UnusedParameter.Local
        var maker = () => delegate (int b4) { Console.WriteLine(1); }; // UnusedParameter.Local
        many[0](1);
        maker()(1);
        arm(1);
        Action<int> named = delegate (int a17) { Console.WriteLine(nameof(a17)); };
        Action<int> written = delegate (int a18) { a18 = 1; };
        new Holder(delegate (int a19) { Console.WriteLine(1); }).Run(); // UnusedParameter.Local UnusedAnonymousMethodSignature
        Console.WriteLine(Infer(delegate (int a20) { Console.WriteLine(1); }, 1)); // UnusedParameter.Local UnusedAnonymousMethodSignature
        Console.WriteLine(Only(delegate (int a21) { Console.WriteLine(1); })); // UnusedParameter.Local
        Take((int a22) => Console.WriteLine(1)); // UnusedParameter.Local
        Console.WriteLine($"{two(1, "")}{half(1, "")}{o}{r}{v}{cast}{none}{fixedOne(1)}{named}{written}{Made()}");
        Fired?.Invoke(null, EventArgs.Empty);
    }

    private static Action<int> Made()
    {
        return delegate (int a23) { Console.WriteLine(1); }; // UnusedParameter.Local UnusedAnonymousMethodSignature
    }
}
