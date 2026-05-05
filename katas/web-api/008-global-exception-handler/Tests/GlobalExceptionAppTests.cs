using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Solution;
using Xunit;

namespace Tests;

public class GlobalExceptionAppTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        GlobalExceptionApp.Configure(builder.Services);

        _app = builder.Build();
        _app.UseExceptionHandler();
        GlobalExceptionApp.MapEndpoints(_app);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Successful_request_returns_200()
    {
        var resp = await _client.GetAsync("/products/42");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task NotFound_exception_maps_to_404_problem()
    {
        var resp = await _client.GetAsync("/products/404");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("Not Found", body);
    }

    [Fact]
    public async Task Validation_exception_maps_to_400_problem()
    {
        var resp = await _client.GetAsync("/products/400");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("Validation Failed", body);
        // System.Text.Json may escape '>' as >; assert on tokens that don't depend on escaping.
        Assert.Contains("\"errors\"", body);
        Assert.Contains("\"id\"", body);
        Assert.Contains("1000", body);
    }

    [Fact]
    public async Task Unauthorized_exception_maps_to_401()
    {
        var resp = await _client.GetAsync("/products/401");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Unknown_exception_maps_to_500_with_safe_message()
    {
        var resp = await _client.GetAsync("/products/500");
        Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal boom", body);
        Assert.Contains("unexpected error", body, StringComparison.OrdinalIgnoreCase);
    }
}
