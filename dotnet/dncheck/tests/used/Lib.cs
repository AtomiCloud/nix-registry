using System.Collections;
using System.Runtime.CompilerServices;

namespace Lib;

// Everything here is used, but by syntax that never says its name. Nothing may be reported.
public static class Used
{
    public static int Run()
    {
        var (first, second) = new Pair(1, 2);
        var matched = (object)new Matched(1, 2) is Matched(1, 2);
        foreach (var (key, value) in new[] { new Entry(1, 2) }) first += key + value;
        _ = new ImplicitChild();
        _ = new ExplicitChild();
        _ = new SilentChild();
        _ = new PrimaryChild(1);
        using var resource = new Resource();
        using (new Resource()) first++;
        Items items = [1, 2, .. new Items()];
        Built built = [3, 4];
        var ranged = new Ranged();
        var listed = new Listed() is [1, ..];
        var flag = new Flag(first);
        if (flag) first++;
        while (new LoopFlag(first)) first--;
        var sum = new Vector(1) == new Vector(2);
        var order = new Vector(1) < new Vector(2);
        Log($"x {first}");
        return first + second + One(matched) + One(listed) + One(sum) + One(order) + ranged[1..2] + ranged[^1] + items.Count() + built.Count() + resource.Value;

        static int One(bool yes) => yes ? 1 : 0;
    }

    private static void Log(Handler handler) => Console.WriteLine(handler.Text);
}

public record Pair(int First, int Second);

public record Matched(int Left, int Right);

public record Entry(int Key, int Value);

public abstract class Basis
{
    protected Basis() => Console.WriteLine("called without a word");

    protected Basis(int x) => Console.WriteLine(x);
}

public class ImplicitChild : Basis
{
    public ImplicitChild() => Console.WriteLine();
}

public class ExplicitChild : Basis
{
    public ExplicitChild()
        : base(1)
    {
    }
}

public abstract class SilentBasis
{
    protected SilentBasis() => Console.WriteLine();

    protected SilentBasis(int x) => Console.WriteLine(x);
}

public class SilentChild : SilentBasis;

public class PrimaryChild(int x) : SilentBasis(x);

public ref struct Resource
{
    public readonly int Value => 1;

    public readonly void Dispose() => Console.WriteLine();
}

public class Items : IEnumerable<int>
{
    private readonly List<int> items = [];

    public void Add(int item) => this.items.Add(item);

    public IEnumerator<int> GetEnumerator() => this.items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}

[CollectionBuilder(typeof(Builder), "Make")]
public class Built(int[] items) : IEnumerable<int>
{
    public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}

public static class Builder
{
    public static Built Make(ReadOnlySpan<int> items) => new(items.ToArray());
}

public class Ranged
{
    public int Length => 3;

    public int this[int i] => i;

    public int Slice(int start, int length) => start + length;
}

public class Listed
{
    public int Count => 3;

    public int this[int i] => i;
}

public readonly struct Flag(int value)
{
    private readonly int value = value;

    public static bool operator true(Flag f) => f.value > 0;

    public static bool operator false(Flag f) => f.value <= 0;
}

public readonly struct LoopFlag(int value)
{
    private readonly int value = value;

    public static bool operator true(LoopFlag f) => f.value > 0;

    public static bool operator false(LoopFlag f) => f.value <= 0;
}

public class Vector(int value)
{
    private readonly int value = value;

    public static bool operator ==(Vector a, Vector b) => a.value == b.value;

    public static bool operator !=(Vector a, Vector b) => a.value != b.value;

    public static bool operator <(Vector a, Vector b) => a.value < b.value;

    public static bool operator >(Vector a, Vector b) => a.value > b.value;

    public override bool Equals(object? obj) => obj is Vector other && other.value == this.value;

    public override int GetHashCode() => this.value;
}

[InterpolatedStringHandler]
public ref struct Handler
{
    public string Text = "";

    public Handler(int literalLength, int formattedCount) => Console.WriteLine();

    public void AppendLiteral(string text) => this.Text += text;

    public void AppendFormatted(int value) => this.Text += value;
}

// Stand-ins for the test frameworks and JetBrains.Annotations.
[AttributeUsage(AttributeTargets.Method)]
public class TestMethodAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method)]
public class TestCaseAttribute(int value) : Attribute
{
    public override string ToString() => $"{value}";
}

[AttributeUsage(AttributeTargets.Class)]
public class MeansImplicitUseAttribute : Attribute;

[MeansImplicitUse]
[AttributeUsage(AttributeTargets.Class)]
public class JobAttribute : Attribute;

public class MsTests
{
    [TestMethod]
    public void Runs() => Console.WriteLine();
}

public class NunitTests
{
    [TestCase(1)]
    public void Runs(int value) => Console.WriteLine(value);
}

[Job]
public class Nightly;

[Job]
public class Weekly;
