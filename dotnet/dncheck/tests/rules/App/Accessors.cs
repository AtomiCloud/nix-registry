using Lib.AccessorsCases;

namespace App;

internal static class UseAccessors
{
    public static async Task Run()
    {
        IWithBody shape = new WithBody();
        Console.WriteLine(shape.Area() + shape.Called() + new WithBody().OnlyThroughClass());
        var a = new Accessors { GetDead = 1 };
        a.Both = a.Both + 1;
        a.Plus += 1;
        a.Times *= 2;
        a.Count++;
        a.Coalesce |= 3;
        a[1] += 2;
        Console.WriteLine(a.SetDead + a.InitDead + a.PrivateSetDead + nameof(Accessors.OnlyNamed) + a["a"] + a["b", 1]);
        Basis b = new Child();
        Console.WriteLine(b.SetInBase + b.VirtualBody + typeof(Loops).GetCustomAttributes(true).Length);
        Console.WriteLine(Loops.Run([1], null!) + Loops.Fixed([1]) + await Loops.Later(null!));
        Console.WriteLine(Mapper.Map<int>(new Exception()) + Mapper.Itself<int>(1, 2) + Mapper.Mapped(new Exception()) + new Saved().Total + new Money { Cents = 1 }.Cents);
    }
}
