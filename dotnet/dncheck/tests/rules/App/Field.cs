using Lib.FieldCases;

namespace App;

internal static class UseField
{
    public static void Run() => Console.WriteLine(new HalfOwn { SemiGetDead = 1 }.Semi);
}
