using Xunit;
using Lib.Seeds;

namespace UnitTest.Seeds;

public class S13_Value
{
    [Fact]
    public void It_should_return_the_fixture_value()
    {
        if (S13TestOnly.S13Value() != 42) throw new InvalidOperationException();
    }
}

internal static class S17DeadInTests
{
    public static int S17NeverUsed() => 42;
}
