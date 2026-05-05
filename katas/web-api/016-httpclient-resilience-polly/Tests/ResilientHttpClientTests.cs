using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Solution;
using Xunit;

namespace Tests;

public class ResilientHttpClientTests
{
    // A test handler that records calls and replies according to a script.
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _statuses;
        public int Calls { get; private set; }

        public ScriptedHandler(params HttpStatusCode[] statuses)
        {
            _statuses = new Queue<HttpStatusCode>(statuses);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var status = _statuses.Count > 0 ? _statuses.Dequeue() : HttpStatusCode.OK;
            var resp = new HttpResponseMessage(status)
            {
                Content = new StringContent($"\"sunny:{request.RequestUri?.Segments.Last()}\"")
            };
            return Task.FromResult(resp);
        }
    }

    [Fact]
    public async Task Plain_client_does_not_retry_on_transient_failures()
    {
        var handler = new ScriptedHandler(HttpStatusCode.ServiceUnavailable);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.weather.example/") };
        var client = new WeatherClient(http);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetForecastAsync("mumbai", default));
        Assert.Equal(1, handler.Calls);   // only one attempt
    }

    [Fact]
    public async Task Resilient_client_retries_on_transient_failures()
    {
        // First two responses are 503; third is 200.
        var handler = new ScriptedHandler(
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.OK);

        var services = new ServiceCollection();
        services.AddResilientWeatherClient();

        // Replace the inner handler with our scripted handler for the typed client.
        services.AddHttpClient(nameof(WeatherClient))
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        var sp = services.BuildServiceProvider();
        var client = sp.GetRequiredService<WeatherClient>();

        var result = await client.GetForecastAsync("mumbai", default);

        Assert.Contains("sunny", result);
        Assert.Equal(3, handler.Calls);  // 1st + 2 retries before success
    }

    [Fact]
    public async Task Resilient_client_eventually_gives_up_after_max_retries()
    {
        // All responses fail.
        var handler = new ScriptedHandler(
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable);

        var services = new ServiceCollection();
        services.AddResilientWeatherClient();
        services.AddHttpClient(nameof(WeatherClient))
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        var sp = services.BuildServiceProvider();
        var client = sp.GetRequiredService<WeatherClient>();

        await Assert.ThrowsAnyAsync<Exception>(() => client.GetForecastAsync("mumbai", default));

        // 1 initial attempt + up to 3 retries = up to 4 calls before giving up.
        Assert.True(handler.Calls >= 2, $"Expected at least 2 calls; got {handler.Calls}");
        Assert.True(handler.Calls <= 4, $"Expected at most 4 calls; got {handler.Calls}");
    }

    [Fact]
    public async Task Plain_registration_yields_typed_client_via_DI()
    {
        var services = new ServiceCollection();
        services.AddPlainWeatherClient();
        var sp = services.BuildServiceProvider();

        var c1 = sp.GetRequiredService<WeatherClient>();
        var c2 = sp.GetRequiredService<WeatherClient>();

        // IHttpClientFactory makes the typed client transient — different instances per request.
        Assert.NotSame(c1, c2);
    }
}
