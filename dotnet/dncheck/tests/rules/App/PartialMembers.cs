using Lib.PartialMembersCases;

namespace App;

internal static class UsePartialMembers
{
    public static void Run() => Console.WriteLine(new Newer(1)[1] + new Newer(1)[1, 2]);
}
