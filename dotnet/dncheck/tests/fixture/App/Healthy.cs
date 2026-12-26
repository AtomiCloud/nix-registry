using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace App;

// Everything here is used, but only a framework or the hierarchy shows it. Nothing may be reported.
public interface IClock
{
    Task<int> Now(CancellationToken ct);
}

public class Clock : IClock
{
    public async Task<int> Now(CancellationToken ct)
    {
        await Task.Delay(1, ct);
        return 1;
    }
}

public class CachedClock(Clock inner) : IClock
{
    public Task<int> Now(CancellationToken ct) => inner.Now(ct);
}

public class Middleware(RequestDelegate next)
{
    public Task Invoke(HttpContext context) => next(context);
}

public record Reply(string Name);

public static class Healthy
{
    public static async Task<int> Run()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Clock>();
        services.AddSingleton<IClock, CachedClock>();
        await using var provider = services.BuildServiceProvider();
        var app = new ApplicationBuilder(provider);
        app.UseMiddleware<Middleware>();
        var reply = JsonSerializer.Deserialize<Reply>("""{"Name":"x"}""");
        return await provider.GetRequiredService<IClock>().Now(CancellationToken.None) + (reply?.Name.Length ?? 0);
    }
}
