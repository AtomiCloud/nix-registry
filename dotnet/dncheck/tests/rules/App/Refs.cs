using Lib.RefsCases;

namespace App;

internal static class UseRefs
{
    public static async Task Run()
    {
        var n = 1;
        Refs.Set(ref n);
        Refs.Out(out var m);
        Console.WriteLine(n + m + Refs.Fill([1, 2]));
        var o = new OnlyNamed(1, 2, 3);
        Console.WriteLine(o.NamedAndRead + nameof(OnlyNamed.NamedAlone) + nameof(OnlyNamed.NamedAndRead) + nameof(OnlyNamed2.NamedAlone));
        object two = new OnlyNamed2(1);
        Console.WriteLine(two.GetHashCode());
        var p = new Plus();
        p.AutoPlus += 1;
        p.AutoTimes *= 2;
        p.AutoCount++;
        p.AutoNamedAndSet = 1;
        Console.WriteLine(p.AutoNamedAndRead + nameof(Plus.AutoNamedAndSet) + nameof(Plus.AutoNamedAndRead));
        var one = Json.One("{}")!;
        Console.WriteLine(one.Read + one.Deep.DeepRead + one.Many.Length);
        Console.WriteLine((await Json.Two(new HttpClient()))!.Read2);
    }
}
