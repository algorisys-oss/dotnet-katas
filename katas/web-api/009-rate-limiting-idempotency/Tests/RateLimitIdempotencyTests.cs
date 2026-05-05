using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Solution;
using Xunit;

namespace Tests;

public class RateLimitIdempotencyTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        // reset shared static counter so tests don't bleed numbers
        RateLimitIdempotencyApp.OrderId = 0;

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        RateLimitIdempotencyApp.Configure(builder.Services);

        _app = builder.Build();
        _app.UseRateLimiter();
        _app.UseIdempotency();
        RateLimitIdempotencyApp.MapEndpoints(_app);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Repeated_post_with_same_idempotency_key_returns_cached_response()
    {
        var req1 = new HttpRequestMessage(HttpMethod.Post, "/orders");
        req1.Headers.Add("Idempotency-Key", "abc-123");
        var resp1 = await _client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
        var body1 = await resp1.Content.ReadAsStringAsync();

        var req2 = new HttpRequestMessage(HttpMethod.Post, "/orders");
        req2.Headers.Add("Idempotency-Key", "abc-123");
        var resp2 = await _client.SendAsync(req2);
        var body2 = await resp2.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        Assert.Equal(body1, body2);
        Assert.Equal("true", resp2.Headers.GetValues("X-Idempotent-Replay").First());
    }

    [Fact]
    public async Task Different_idempotency_keys_create_distinct_orders()
    {
        var bodies = new List<string>();
        foreach (var key in new[] { "k1", "k2", "k3" })
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/orders");
            req.Headers.Add("Idempotency-Key", key);
            var resp = await _client.SendAsync(req);
            bodies.Add(await resp.Content.ReadAsStringAsync());
        }

        Assert.Equal(3, bodies.Distinct().Count());
    }

    [Fact]
    public async Task Rate_limit_returns_429_after_exceeding_window()
    {
        var statuses = new List<HttpStatusCode>();
        for (int i = 0; i < 6; i++)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/orders");
            req.Headers.Add("Idempotency-Key", $"req-{i}");
            var resp = await _client.SendAsync(req);
            statuses.Add(resp.StatusCode);
        }
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
    }

    [Fact]
    public async Task Get_unmapped_returns_404_not_429()
    {
        var resp = await _client.GetAsync("/missing");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}
