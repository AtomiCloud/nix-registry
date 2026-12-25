namespace Lib.PartialCases;

public interface IRun
{
    void Run(int here); // UnusedParameter.Global
}

public partial class Parts : IRun
{
    public void Start()
    {
        this.Across(1);
        this.Second(1, 2);
        this.Used(1);
        this.NotWritten(1);
        this.Underscore(1);
        this.Renamed(1);
        this.Same(1);
        Console.WriteLine(this.Gives(1));
        Taken(this.Given);
        Shared(1);
    }

    public partial void Run(int here);

    partial void Across(int here);

    partial void Second(int read, int here);

    partial void Used(int here);

    partial void NotWritten(int here);

    partial void Underscore(int _);

    partial void Renamed(int one);

    partial void Same(int here);

    partial void Same(int here) => Console.WriteLine(1); // UnusedParameterInPartialMethod

    private partial int Gives(int here);

    private partial void Given(int here);

    static partial void Shared(int here);

    private static void Taken(Action<int> action) => action(1);
}

public partial class Parts
{
    public partial void Run(int here) => Console.WriteLine(1);

    partial void Across(int here) => Console.WriteLine(1); // UnusedParameterInPartialMethod

    partial void Second(int read, int here) => Console.WriteLine(read); // UnusedParameterInPartialMethod

    partial void Used(int here) => Console.WriteLine(here);

    partial void Underscore(int _) => Console.WriteLine(1);

#pragma warning disable CS8826
    partial void Renamed(int two) => Console.WriteLine(1); // UnusedParameterInPartialMethod
#pragma warning restore CS8826

    private partial int Gives(int here) => 1; // UnusedParameterInPartialMethod

    private partial void Given(int here) => Console.WriteLine(1);

    static partial void Shared(int here) => Console.WriteLine(1); // UnusedParameterInPartialMethod

    partial void Announced(int here) => Console.WriteLine(1); // UnusedParameterInPartialMethod
}
