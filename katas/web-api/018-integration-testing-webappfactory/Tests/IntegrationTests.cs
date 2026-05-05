using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Solution;
using Xunit;

namespace Tests;

public class IntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public IntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Greet_endpoint_returns_personalised_message()
    {
        var client = _factory.CreateClient();
        var greeting = await client.GetFromJsonAsync<Greeting>("/greet/Priya");

        Assert.NotNull(greeting);
        Assert.Contains("Priya", greeting!.Message);
    }

    [Fact]
    public async Task Now_endpoint_returns_a_time()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/now");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("time", body);
    }

    [Fact]
    public async Task Missing_route_returns_404()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}

// Per-test factory replacing the IClock service — the canonical "swap a dependency" pattern.
public class FixedClock : IClock
{
    public DateTimeOffset Now { get; }
    public FixedClock(DateTimeOffset now) => Now = now;
}

public class CustomFactoryTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public CustomFactoryTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Custom_factory_can_replace_IClock_service()
    {
        // Override DI registration via WithWebHostBuilder.
        var morningFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(new FixedClock(new DateTimeOffset(2024, 1, 1, 9, 0, 0, TimeSpan.Zero)));
            });
        });

        var client = morningFactory.CreateClient();
        var greeting = await client.GetFromJsonAsync<Greeting>("/greet/Alex");

        Assert.NotNull(greeting);
        Assert.StartsWith("Good morning", greeting!.Message);
    }

    [Fact]
    public async Task Different_clock_yields_different_greeting()
    {
        var eveningFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(new FixedClock(new DateTimeOffset(2024, 1, 1, 20, 0, 0, TimeSpan.Zero)));
            });
        });

        var client = eveningFactory.CreateClient();
        var greeting = await client.GetFromJsonAsync<Greeting>("/greet/Alex");

        Assert.NotNull(greeting);
        Assert.StartsWith("Good evening", greeting!.Message);
    }
}
