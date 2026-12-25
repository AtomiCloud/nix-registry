using Lib.NamedCases;

namespace App;

internal static class UseNamed
{
    public static void Run()
    {
        var n = new Names();
        Console.WriteLine(n.Go(1, "a"));
        Up u = new Down();
        u.GetterDead = 1;
        u.Bodies = 1;
        new Down().SetterInChild = 1;
        new Down().BodiesInChild = 1;
        Console.WriteLine(u.SetterDead + u.SetterInChild + new Down().GetterInChild + u.BodiesInChild);
        Up.Inner inner = new Down.Real();
        Console.WriteLine(inner);
        new Down.Real().OnlyInChild = 1;
        IName name = new Name1();
        name.Name = "a";
        name.Explicit = 1;
        var direct = new Name1();
        direct.ThroughClass = 1;
        Console.WriteLine(direct.ThroughClass + new Indexers()[1, 2] + (new Indexers() + new Indexers())["a"]);
        new Lambdas().Run();
    }
}
