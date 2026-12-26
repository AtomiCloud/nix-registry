using System.Text.Json;

namespace Lib.RefsCases;

public static class Refs
{
    public static int Fill(int[] cells)
    {
        foreach (ref var cell in cells.AsSpan())
        {
            cell = 1;
        }

        ref var first = ref cells[0];
        first = 2;

        foreach (ref var next in cells.AsSpan())
        {
            next++;
        }

        ref var last = ref cells[^1];
        last += 3;
        ref var never = ref cells[0]; // UnusedVariable
        foreach (ref readonly var alsoNever in cells.AsSpan()) Console.WriteLine(1); // UnusedVariable
        var copy = cells[0]; // NotAccessedVariable
        copy = 4;
        var span = new Holder(ref cells[0]);
        span.Set();
        return cells.Length;
    }

    public static void Set(ref int given) => given = 5;

    public static void Out(out int given) => given = 5;
}

public ref struct Holder(ref int start)
{
    private ref int cell = ref start;

    public void Set() => this.cell = 1;
}

public record OnlyNamed(int NamedAlone, int NamedAndRead, int NotNamed); // NotAccessedPositionalProperty.Global NotAccessedPositionalProperty.Global

public record struct OnlyNamed2(int NamedAlone); // NotAccessedPositionalProperty.Global

public class Plus
{
    public int AutoPlus { get; set; }

    public int AutoTimes { get; set; }

    public int AutoCount { get; set; }

    public int AutoNamedAndSet { get; set; }

    public int AutoNamedAndRead { get; set; }
}

public class FromJson
{
    public int Read { get; set; }

    public int NobodyReads { get; init; }

    public Inner Deep { get; set; } = new();

    public Inner[] Many { get; set; } = [];

    public class Inner
    {
        public int DeepRead { get; set; }

        public int DeepNobody { get; set; } // UnusedAutoPropertyAccessor.Global
    }
}

public record FromJson2(int Read2, int NobodyReads2);

public static class Json
{
    public static FromJson? One(string text) => JsonSerializer.Deserialize<FromJson>(text);

    public static async Task<FromJson2?> Two(HttpClient http) => await System.Net.Http.Json.HttpClientJsonExtensions.GetFromJsonAsync<FromJson2>(http, "x");
}
