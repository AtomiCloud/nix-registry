using Lib.DelegatesCases;

namespace App;

internal static class UseDelegates
{
    public static void Run()
    {
        new Groups().Run();
        IOnly only = new Only();
        only.Set = 1;
        Console.WriteLine(only.Get);
        new Only().SetThere = 1;
        Console.WriteLine(new Only().GetThere);
        OnlyBase b = new OnlyChild();
        Console.WriteLine(b);
        new OnlyChild().SetThere = 1;
        Console.WriteLine(new OnlyChild().GetThere + new OnlyChild().ReadOnlyThere);
    }
}
