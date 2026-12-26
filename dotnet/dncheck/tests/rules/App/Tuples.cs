using Lib.TuplesCases;

namespace App;

internal static class UseTuples
{
    public static void Run()
    {
        var (a1, _) = Tuples.PlusIgnored();
        Tuples.PlusIgnored();
        var (a2, _) = Tuples.PlusOtherPart();
        Console.WriteLine(a1 + a2 + Tuples.PlusOtherPart().B);
        var (a3, _) = Tuples.PlusWhole();
        Console.WriteLine(Tuples.PlusWhole());
        var (a4, _) = Tuples.PlusLocal();
        var whole = Tuples.PlusLocal();
        var (a5, _) = Tuples.PlusDelegate();
        Func<(int A, int B)> later = Tuples.PlusDelegate;
        Console.WriteLine(a3 + a4 + whole.A + a5 + later().A);
        var (a6, _) = Tuples.TheOther();
        var (_, b6) = Tuples.TheOther();
        var (a7, _) = Tuples.Twice();
        var (b7, _) = Tuples.Twice();
        int a8;
        (a8, _) = Tuples.Assigned();
        Tuples.Ignored();
        var (a9, _, _) = Tuples.Three();
        var (a10, _) = Tuples.Generic("a");
        Console.WriteLine($"{a6}{b6}{a7}{b7}{a8}{a9}{a10}{Tuples.UseHidden()}{Tuples.Self(2)}");
        IGive give = new Give();
        var (a11, _) = give.FromInterface();
        Giver giver = new GiverChild();
        var (a12, _) = giver.FromBase();
        Console.WriteLine(a11 + a12);
    }
}
