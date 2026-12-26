using System.Text.Json.Serialization;

namespace Lib.IncludedCases;

// [JsonInclude] says that a serializer uses it, and says nothing about its type.
public class Included
{
    [JsonInclude]
    private int field = 1;

    [JsonInclude]
    public int Open = 1;

    [JsonInclude]
    private int Hidden { get; set; } = 1;

    [JsonInclude]
    internal int Inside { get; set; } = 1;

    [JsonPropertyName("x")]
    private int OnlyNamed { get; set; } = 1; // UnusedMember.Local

    [JsonPropertyName("y")]
    public int NamedAndPublic { get; set; } = 1; // UnusedMember.Global

    private int Plain { get; set; } = 1; // UnusedMember.Local
}
