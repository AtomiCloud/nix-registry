using Microsoft.CodeAnalysis;

namespace DnCheck;

/// <summary>Library methods that use code without naming its members.</summary>
internal static class Frameworks
{
    public const string Configuration = "IEntityTypeConfiguration", Validator = "IValidator", InternalValidator = "IValidator:internal", Container = "container";

    /// <summary>The name under which a scan of a project for one kind of class counts as a use.</summary>
    public static string Scan(string project, string kind) => $"scan:{project}:{kind}";

    /// <summary>The kind of class that a method creates from a whole assembly, where a base type does not say enough: what is internal, or takes arguments, is left out.</summary>
    public static string? ScannedBy(string method) => method switch
    {
        "ApplyConfigurationsFromAssembly" => Configuration,
        "AddValidatorsFromAssembly" or "AddValidatorsFromAssemblyContaining" => Validator,
        // Autofac, and Scrutor. What they leave out stands in calls behind this one, and is not looked at.
        "RegisterAssemblyTypes" or "FromAssemblyOf" or "FromAssembliesOf" or "FromAssemblies" => Container,
        _ => null,
    };

    /// <summary>The method writes out the public properties of the values it is given.</summary>
    public static bool Serializes(string type, string method) => type switch
    {
        "JsonSerializer" => method.StartsWith("Serialize", StringComparison.Ordinal),
        "JsonContent" => method == "Create",
        "HttpClientJsonExtensions" => method is "PostAsJsonAsync" or "PutAsJsonAsync" or "PatchAsJsonAsync",
        "HttpResponseJsonExtensions" => method == "WriteAsJsonAsync",
        "Results" or "TypedResults" => method is "Ok" or "Json" or "Created" or "CreatedAtRoute" or "Accepted" or "AcceptedAtRoute" or "BadRequest" or "Conflict" or "NotFound" or "UnprocessableEntity" or "InternalServerError",
        "ControllerBase" or "Controller" or "PageModel" or "PageBase" => method is "Ok" or "Json" or "Created" or "CreatedAtAction" or "CreatedAtRoute" or "Accepted" or "AcceptedAtAction" or "AcceptedAtRoute" or "BadRequest" or "Conflict" or "NotFound" or "UnprocessableEntity" or "StatusCode",
        "ClientProxyExtensions" or "HubConnectionExtensions" => method is "SendAsync" or "InvokeAsync",
        "JSRuntimeExtensions" or "JSObjectReferenceExtensions" or "JSInProcessRuntimeExtensions" or "IJSRuntime" or "IJSObjectReference" => method.StartsWith("Invoke", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>It is made for one type, whose members it sets and reads. Only the newest .NET marks these.</summary>
    public static bool Serializes(string type) => type is "XmlSerializer" or "DataContractSerializer" or "DataContractJsonSerializer";

    /// <summary>`typeof(T).GetProperties()` and what is like it.</summary>
    public static bool LooksInside(string method) => method.StartsWith("GetPropert", StringComparison.Ordinal) || method.StartsWith("GetField", StringComparison.Ordinal) || method.StartsWith("GetMember", StringComparison.Ordinal) || method.StartsWith("GetRuntime", StringComparison.Ordinal);

    /// <summary>It only says whether something is in order, as in `Guard.NotNull(order)`.</summary>
    public static bool OnlyChecks(ISymbol method) => new[] { method.Name, method.ContainingType.Name }.Any(n => n.Contains("Null", StringComparison.Ordinal) || new[] { "Guard", "Ensure", "Throw", "Check", "Require", "Verify", "Assert", "Validate" }.Any(w => n.StartsWith(w, StringComparison.Ordinal)));

    /// <summary>The method makes text of the objects it is given.</summary>
    public static bool Prints(string type, string method) => type switch
    {
        "Console" or "TextWriter" or "StreamWriter" or "Debug" or "Trace" => method.StartsWith("Write", StringComparison.Ordinal),
        "String" => method is "Format" or "Concat" or "Join",
        "StringBuilder" => method.StartsWith("Append", StringComparison.Ordinal),
        "Convert" => method == "ToString",
        "LoggerExtensions" => method.StartsWith("Log", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>The method takes a handler whose parameters come from a request and whose result becomes the response.</summary>
    public static bool Routes(string type, string method) => type == "EndpointRouteBuilderExtensions" && method.StartsWith("Map", StringComparison.Ordinal);

    public static bool IsOfNet(ISymbol symbol)
    {
        var space = symbol.ContainingNamespace;
        while (space is { ContainingNamespace.IsGlobalNamespace: false }) space = space.ContainingNamespace;
        return space?.Name == "System";
    }

    /// <summary>.NET compares what it gets for this type parameter: a key, one of a set, or one to be found.</summary>
    public static bool Compares(ISymbol symbol, string parameter) => (parameter == "TKey" || symbol.Name is "HashSet" or "ISet" or "IReadOnlySet" or "FrozenSet" or "ImmutableHashSet" or "IImmutableSet" or "EqualityComparer" or "IEqualityComparer"
        or "Distinct" or "Union" or "Intersect" or "Except" or "SequenceEqual" or "ToHashSet" or "ToFrozenSet" or "ToImmutableHashSet" or "Contains" or "IndexOf" or "LastIndexOf" or "Remove") && IsOfNet(symbol);

    /// <summary>`Assert.Equal(expected, order)`, `order.ShouldBe(expected)`.</summary>
    public static bool ComparesInTest(ISymbol symbol) => (IsForTests(symbol) || symbol.ContainingNamespace?.Name == "Shouldly") && (symbol.Name.Contains("Equal", StringComparison.Ordinal) || symbol.Name.Contains("Contain", StringComparison.Ordinal) || symbol.Name.EndsWith("Be", StringComparison.Ordinal));

    /// <summary>The attribute names a member in a string, and the test framework reads it.</summary>
    public static bool NamesMember(string attribute) => attribute is "MemberDataAttribute" or "TestCaseSourceAttribute" or "ValueSourceAttribute" or "DynamicDataAttribute";

    /// <summary>A test framework creates what an attribute names. It sets and reads nothing in it, and its methods make nothing.</summary>
    public static bool IsForTests(ISymbol symbol) =>
        symbol.ContainingNamespace?.ToDisplayString() is { } name && new[] { "Xunit", "NUnit", "TUnit", "Microsoft.VisualStudio.TestTools" }.Any(f => name == f || name.StartsWith(f + ".", StringComparison.Ordinal));

    /// <summary>The test framework creates the type argument.</summary>
    public static bool IsFixture(string type) => type is "IClassFixture" or "ICollectionFixture" or "IAssemblyFixture";
}
