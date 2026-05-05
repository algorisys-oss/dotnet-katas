using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Solution;
using Xunit;

namespace Tests;

public class HealthCheckTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthCheckTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Liveness_responds_healthy_even_when_dependencies_fail()
    {
        var custom = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton(new DatabaseProbe { IsHealthy = false, FailureReason = "connection refused" });
            s.AddSingleton(new DownstreamProbe { IsHealthy = false });
        }));

        var resp = await custom.CreateClient().GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("Healthy", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Readiness_returns_503_when_database_is_down()
    {
        var custom = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton(new DatabaseProbe { IsHealthy = false, FailureReason = "connection refused" });
            s.AddSingleton(new DownstreamProbe { IsHealthy = true });
        }));

        var resp = await custom.CreateClient().GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
    }

    [Fact]
    public async Task Readiness_returns_200_Degraded_when_only_downstream_is_slow()
    {
        // Degraded is NOT unhealthy — the service is still up, just impaired.
        // The endpoint returns 200 with body "Degraded" by default.
        var custom = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton(new DatabaseProbe { IsHealthy = true });
            s.AddSingleton(new DownstreamProbe { IsHealthy = false, FailureReason = "slow" });
        }));

        var resp = await custom.CreateClient().GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("Degraded", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Readiness_returns_200_Healthy_when_everything_is_up()
    {
        var resp = await _factory.CreateClient().GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("Healthy", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Combined_health_endpoint_includes_all_checks()
    {
        var resp = await _factory.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        // All three checks pass when probes are healthy → top-level Healthy.
        Assert.Equal("Healthy", await resp.Content.ReadAsStringAsync());
    }
}
