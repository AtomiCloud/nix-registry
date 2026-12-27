namespace Lib.TuplesCases;

public interface IGive
{
    (int A, int B) FromInterface(); // UnusedTupleComponentInReturnValue
}

public class Give : IGive
{
    public (int A, int B) FromInterface() => (1, 2);
}

public abstract class Giver
{
    public abstract (int A, int B) FromBase(); // UnusedTupleComponentInReturnValue
}

public class GiverChild : Giver
{
    public override (int A, int B) FromBase() => (1, 2);
}

public static class Tuples
{
    public static (int A, int B) PlusIgnored() => (1, 2); // UnusedTupleComponentInReturnValue

    public static (int A, int B) PlusOtherPart() => (1, 2);

    public static (int A, int B) PlusWhole() => (1, 2);

    public static (int A, int B) PlusLocal() => (1, 2);

    public static (int A, int B) PlusDelegate() => (1, 2);

    public static (int A, int B) TheOther() => (1, 2);

    public static (int A, int B) Twice() => (1, 2); // UnusedTupleComponentInReturnValue

    public static (int A, int B) Assigned() => (1, 2); // UnusedTupleComponentInReturnValue

    public static (int A, int B) Ignored() => (1, 2); // UnusedMethodReturnValue.Global

    public static (int A, int B, int C) Three() => (1, 2, 3); // UnusedTupleComponentInReturnValue UnusedTupleComponentInReturnValue

    public static (T A, int B) Generic<T>(T x) => (x, 2); // UnusedTupleComponentInReturnValue

    public static int UseHidden()
    {
        var (a, _) = Hidden();
        return a;
    }

    private static (int A, int B) Hidden() => (1, 2); // UnusedTupleComponentInReturnValue

    public static (int A, int B) Self(int n)
    {
        if (n == 0) return (1, 2);
        var (a, b) = Self(n - 1);
        return (b, a);
    }
}
