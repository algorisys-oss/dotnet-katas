using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.RateLimiting;

namespace Solution;

public interface IIdempotencyStore
{
    Task<(bool Found, string? CachedResponse)> TryGetAsync(string key, CancellationToken ct);
    Task SetAsync(string key, string response, CancellationToken ct);
}

public class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, string> _store = new();

    public Task<(bool Found, string? CachedResponse)> TryGetAsync(string key, CancellationToken ct) =>
        Task.FromResult(_store.TryGetValue(key, out var v) ? (true, (string?)v) : (false, null));

    public Task SetAsync(string key, string response, CancellationToken ct)
    {
        _store[key] = response;
        return Task.CompletedTask;
    }
}

public static class IdempotencyExtensions
{
    public const string HeaderName = "Idempotency-Key";

    public static IApplicationBuilder UseIdempotency(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Method != "POST" && ctx.Request.Method != "PUT")
            {
                await next(); return;
            }
            if (!ctx.Request.Headers.TryGetValue(HeaderName, out var keyValues))
            {
                await next(); return;
            }
            var key = keyValues.ToString();
            var store = ctx.RequestServices.GetRequiredService<IIdempotencyStore>();

            var existing = await store.TryGetAsync(key, ctx.RequestAborted);
            if (existing.Found)
            {
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.Headers["X-Idempotent-Replay"] = "true";
                await ctx.Response.WriteAsync(existing.CachedResponse ?? "", ctx.RequestAborted);
                return;
            }

            var originalBody = ctx.Response.Body;
            using var capture = new MemoryStream();
            ctx.Response.Body = capture;
            try
            {
                await next();
                capture.Position = 0;
                var body = await new StreamReader(capture).ReadToEndAsync();
                if (ctx.Response.StatusCode is >= 200 and < 300)
                    await store.SetAsync(key, body, ctx.RequestAborted);

                capture.Position = 0;
                await capture.CopyToAsync(originalBody);
            }
            finally
            {
                ctx.Response.Body = originalBody;
            }
        });
}

public static class RateLimitIdempotencyApp
{
    public static void Configure(IServiceCollection services)
    {
        services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 3,
                        Window = TimeSpan.FromSeconds(1),
                        QueueLimit = 0
                    }));

            options.OnRejected = async (ctx, ct) =>
            {
                ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                ctx.HttpContext.Response.Headers["Retry-After"] = "1";
                await ctx.HttpContext.Response.WriteAsync("rate limit exceeded", ct);
            };
        });
    }

    public static int OrderId;

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/orders", () =>
        {
            var id = Interlocked.Increment(ref OrderId);
            return Results.Ok(new { OrderId = id });
        });
    }
}
