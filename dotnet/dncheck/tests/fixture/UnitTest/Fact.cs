namespace Xunit;

// Stands in for the test framework, so the fixture builds without a network.
[AttributeUsage(AttributeTargets.Method)]
public sealed class FactAttribute : Attribute;
