using System.Text;
using System.Diagnostics;

namespace Lib.Style;

public class StyleSeeds
{
    private int counter = 0;
    private object gate = new object();
    private readonly List<int> list = new List<int>();

    public int Counter { get { return this.counter; } }

    public string A(object o, string? s, int[] xs)
    {
        if (s == null) throw new ArgumentNullException(nameof(s));
        var str = o as string;
        if (str != null) Console.WriteLine(str);
        if (o is int) { var i = (int)o; Console.WriteLine(i); }
        int n;
        if (int.TryParse(s, out n)) Console.WriteLine(n);
        var sb = new StringBuilder();
        var p = new P();
        p.X = 1;
        p.Y = 2;
        var l = new List<int>();
        l.Add(1);
        l.Add(2);
        var v = s != null ? s : "x";
        var w = s == null ? null : s.ToString();
        Func<int, int> f = (int x) => { return x + 1; };
        n = n + 1;
        var last = xs[xs.Length - 1];
        var tail = s.Substring(1, s.Length - 1);
        var t = (first: 1, second: 2);
        var tuple = (first: t.first, second: t.second);
        var same = object.ReferenceEquals(s, null);
        var b = n > 1 ? true : false;
        var text = $"{n.ToString()} {last} {tail}";
        lock (gate) { counter++; }
        switch (n) { case 1: return "a"; case 2: return "b"; default: break; }
        var cnt = xs.Where(x => x > 1).Count();
        if (!(o is string)) return default(string)!;
        int[] arr = new int[] { 1, 2 };
        var copied = xs.ToList();
        using (var ms = new MemoryStream()) { ms.WriteByte(1); }
        int Local(int q) { return q; }
        var temp = arr[0]; arr[0] = arr[1]; arr[1] = temp;
        if (f != null) f(1);
        return sb.ToString() + v + w + tuple + same + b + text + cnt + copied + Local(1) + list + typeof(StyleSeeds).Name;
    }

    public class P { public int X { get; set; } public int Y { get; set; } }

    public struct Pt { public int Z; public int Get() { return Z; } }
}
