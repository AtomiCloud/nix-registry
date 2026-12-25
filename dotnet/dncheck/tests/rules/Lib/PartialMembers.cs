namespace Lib.PartialMembersCases;

// JetBrains names both parts of these, dncheck the one with the code.
public partial class Newer
{
    public partial Newer(int here);

    public partial int this[int here] { get; }

    public partial int this[int read, int here] { get; }
}

public partial class Newer
{
    public partial Newer(int here) => Console.WriteLine(1); // UnusedParameter.Local

    public partial int this[int here] => 1; // UnusedParameter.Global

    public partial int this[int read, int here] // UnusedParameter.Global
    {
        get => read;
    }
}
