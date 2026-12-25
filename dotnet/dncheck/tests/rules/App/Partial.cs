using Lib.PartialCases;

namespace App;

internal static class UsePartial
{
    public static void Run()
    {
        new Parts().Start();
        new Parts().Announce();
        IRun run = new Parts();
        run.Run(1);
    }
}
