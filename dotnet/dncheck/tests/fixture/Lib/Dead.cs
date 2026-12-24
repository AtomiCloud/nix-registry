namespace Lib.Seeds;

public class S01NeverUsedType;

internal class S02NeverUsedInternal;

public class S03NeverInstantiated
{
    public static int Touch() => 1;

    public int S03Instance() => 2;
}

public class S04Members
{
    private int s04UnusedField;
    private int s04WriteOnly;
    private readonly int s04NeverAssigned;
    public int S04PublicWriteOnly;

    public int S04NeverRead { get; set; }

    public int S04NeverSet { get; set; }

    public int S04UnusedProperty { get; set; }

    public int S04ComputedUnused => 4;

    public event Action? S04NeverSubscribed;

    public event Action? S04UnusedEvent;

    public S04Members(int value, int s04UnusedParameter)
    {
        this.s04WriteOnly = value;
        this.S04PublicWriteOnly = value;
        this.S04NeverRead = value;
    }

    public int S04Used() => this.s04NeverAssigned + this.S04NeverSet;

    public void S04UnusedMethod() { }

    public int S04ReturnIgnored() => 5;

    public void S04Raise() => this.S04NeverSubscribed?.Invoke();

    public int S04Recursive(int n) => n <= 0 ? 0 : this.S04Recursive(n - 1);

    private static void S04UnusedPrivate() { }

    public static T S04Generic<T, S04UnusedT>(T value) => value;
}

public interface IS05
{
    int S05Used();

    int S05OnlyImplemented();

    int S05NeverViaInterface();
}

public class S05Impl : IS05
{
    public int S05Used() => 1;

    public int S05OnlyImplemented() => 2;

    public int S05NeverViaInterface() => 3;
}

public abstract class S06Base
{
    public abstract int S06Used();

    public virtual int S06OnlyOverridden() => 1;
}

public class S06Derived : S06Base
{
    public override int S06Used() => 1;

    public override int S06OnlyOverridden() => 2;
}

public record S07Positional(int Read, int S07NeverRead);

public enum S08Enum
{
    Used,
    S08UnusedMember,
}

public static class S09Extensions
{
    public static int S09Used(this int value) => value;

    public static int S09Unused(this int value) => value;
}

public class S10Locals
{
    public int Run(int input)
    {
        int s10UnusedVariable;
        var s10NotAccessed = input;
        s10NotAccessed = input + 1;
        int S10UnusedLocal() => 3;
        int S10ParamLocal(int s10LocalUnusedParam) => 4;
        int S10ReturnLocal()
        {
            Console.WriteLine();
            return 1;
        }

        S10ReturnLocal();
        var pair = this.S10Tuple();
        return S10ParamLocal(1) + pair.First;
    }

    private (int First, int S10TupleUnused) S10Tuple() => (1, 2);

    private int S10PrivateReturn()
    {
        Console.WriteLine();
        return 1;
    }

    public void CallPrivate() => this.S10PrivateReturn();
}

public class S11Generic<S11UnusedT>
{
    public int Value() => 1;
}

public class S12Constants
{
    public const int S12Unused = 1;
    public const int Used = 2;
    public static readonly int S12StaticUnused = 3;
}

public static class S13TestOnly
{
    public static int S13Value() => 42;
}

public class S14Nested
{
    private class S14Dead;

    public int Go() => 1;
}

public class S15Primary(int used, int s15Unused)
{
    public int Get() => used;
}

public static class S16SelfOnly
{
    public static int S16A() => S16B();

    public static int S16B() => S16A();
}
