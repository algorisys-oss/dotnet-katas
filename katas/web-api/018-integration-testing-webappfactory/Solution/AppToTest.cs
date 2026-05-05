using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Solution;

public sealed record Greeting(string Message);

// Real production code — services + middleware + endpoints.
public interface IClock
{
    DateTimeOffset Now { get; }
}

public class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.UtcNow;
}

public class GreetingService
{
    private readonly IClock _clock;
    public GreetingService(IClock clock) => _clock = clock;

    public Greeting For(string name)
    {
        var hour = _clock.Now.UtcDateTime.Hour;
        var greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
        return new Greeting($"{greeting}, {name}!");
    }
}

// Encapsulate Program.cs-style configuration so it can be reused by tests.
public static class AppConfig
{
    public static void Configure(IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<GreetingService>();
    }

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/greet/{name}", (string name, GreetingService svc) =>
            Results.Ok(svc.For(name)));

        app.MapGet("/now", (IClock clock) =>
            Results.Ok(new { time = clock.Now }));
    }
}
