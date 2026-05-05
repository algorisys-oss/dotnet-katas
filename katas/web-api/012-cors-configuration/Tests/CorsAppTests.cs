using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Solution;
using Xunit;

namespace Tests;

public class CorsAppTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        CorsApp.Configure(builder.Services);

        _app = builder.Build();
        _app.UseRouting();
        _app.UseCors();
        CorsApp.MapEndpoints(_app);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Allowed_origin_gets_access_control_header()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/private");
        req.Headers.Add("Origin", "https://app.example.com");
        var resp = await _client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(resp.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal("https://app.example.com",
            resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Disallowed_origin_does_not_receive_access_control_header()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/private");
        req.Headers.Add("Origin", "https://evil.example.com");
        var resp = await _client.SendAsync(req);

        // The endpoint still returns 200 (CORS is enforced by browsers, not the server).
        // But the missing Access-Control-Allow-Origin header tells the browser to block.
        Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Wide_open_policy_echoes_any_origin()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/public");
        req.Headers.Add("Origin", "https://anywhere.com");
        var resp = await _client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(resp.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal("*", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Preflight_OPTIONS_returns_allowed_methods_and_headers()
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/private");
        req.Headers.Add("Origin", "https://app.example.com");
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "Authorization, Content-Type");

        var resp = await _client.SendAsync(req);

        Assert.True(resp.Headers.Contains("Access-Control-Allow-Methods"));
        var allowedMethods = resp.Headers.GetValues("Access-Control-Allow-Methods").Single();
        Assert.Contains("POST", allowedMethods);
    }
}
