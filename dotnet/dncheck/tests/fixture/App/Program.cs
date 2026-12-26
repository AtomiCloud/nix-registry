namespace App;

public static class Program
{
    public static async Task<int> Main() => SeedsUser.Use() + await Healthy.Run();
}
