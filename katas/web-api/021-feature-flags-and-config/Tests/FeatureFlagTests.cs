using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Solution;
using Xunit;

namespace Tests;

public class FeatureFlagTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public FeatureFlagTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    private HttpClient ClientWithFlags(Dictionary<string, bool> flags, Dictionary<string, string?>? extra = null)
    {
        return _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((ctx, c) =>
        {
            var dict = new Dictionary<string, string?>();
            foreach (var (k, v) in flags) dict[$"FeatureManagement:{k}"] = v.ToString();
            if (extra is not null) foreach (var (k, v) in extra) dict[k] = v;
            c.AddInMemoryCollection(dict);
        })).CreateClient();
    }

    [Fact]
    public async Task Feature_off_routes_to_old_flow()
    {
        var client = ClientWithFlags(new() { [FeatureFlags.NewCheckout] = false });
        var resp = await client.GetFromJsonAsync<CheckoutResp>("/checkout/100");
        Assert.NotNull(resp);
        Assert.Equal("old", resp!.Flow);
    }

    [Fact]
    public async Task Feature_on_routes_to_new_flow()
    {
        var client = ClientWithFlags(new() { [FeatureFlags.NewCheckout] = true });
        var resp = await client.GetFromJsonAsync<CheckoutResp>("/checkout/100");
        Assert.NotNull(resp);
        Assert.Equal("new", resp!.Flow);
    }

    [Fact]
    public async Task Default_when_unspecified_is_off()
    {
        var client = _factory.CreateClient();    // no flag config
        var resp = await client.GetFromJsonAsync<CheckoutResp>("/checkout/100");
        Assert.NotNull(resp);
        Assert.Equal("old", resp!.Flow);
    }

    [Fact]
    public async Task Config_endpoint_reads_typed_values()
    {
        var client = ClientWithFlags(
            new() { [FeatureFlags.NewCheckout] = false },
            extra: new() { ["Pricing:Currency"] = "USD", ["Pricing:MinOrder"] = "500" });

        var json = await client.GetStringAsync("/config");
        Assert.Contains("USD", json);
        Assert.Contains("500", json);
    }

    [Fact]
    public async Task Config_falls_back_to_defaults_when_section_missing()
    {
        var client = _factory.CreateClient();
        var json = await client.GetStringAsync("/config");
        Assert.Contains("INR", json);     // default currency
        Assert.Contains("100", json);     // default min order
    }

    private sealed record CheckoutResp(string Flow, string Message);
}
