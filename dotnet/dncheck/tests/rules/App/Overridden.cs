using System.Text.Json;
using Lib.OverriddenCases;

namespace App;

internal static class UseOverridden
{
    public static void Run()
    {
        IProps p = new Props();
        p.SetOnlyUsed = 1;
        new Props().SetOnlyInClass = 2;
        p[1] = 2;
        Console.WriteLine(p.GetOnlyUsed);
        Up u = new Down();
        Console.WriteLine(u.AbstractGet + u.AutoVirtual + u.AutoVirtual2 + u["a"] + u[1L]);
        var n = new Named();
        Console.WriteLine(n.NameAndGet + nameof(Named.NameAndGet) + nameof(Named.AutoOnlyName) + nameof(Named.AutoNameAndGet) + n.AutoNameAndGet + n[1]);
        Console.WriteLine(typeof(Filled).GetCustomAttributes(true).Length + JsonSerializer.Serialize(new Rec { InWith = 1 } with { InWith = 2 }));
        var f = JsonSerializer.Deserialize<Filled>("{}")!;
        f.Written = 1;
        (f.Tuple, _) = ((1, 2), 3);
        Console.WriteLine(f.FromJson + (f is { Pattern: 1 } ? 1 : 0) + new Filled { With = 1 }.FromJson);
        Console.WriteLine(new Display());
        Handlers.Hook();
        Handlers.Custom += (_, _) => { };
        Console.WriteLine(Handlers.Nested([]) + Go<Gen>() + JsonSerializer.Serialize(new ShownByAttribute()));

        static int Go<T>() where T : IGen<int>, new() => new T().Make() + T.Count;
    }
}
