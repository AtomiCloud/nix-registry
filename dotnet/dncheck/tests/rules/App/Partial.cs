using Lib.PartialCases;

namespace App;

internal static class UsePartial
{
    public static void Run()
    {
        new Parts().Start();
        IRun run = new Parts();
        run.Run(1);
    }
}
