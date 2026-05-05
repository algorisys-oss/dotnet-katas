using System.Net;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Solution;

// Typed client — wraps HttpClient for a single downstream service.
// Lifetime is managed by IHttpClientFactory; this object is transient.
public class WeatherClient
{
    public const string ClientName = "weather";
    private readonly HttpClient _http;

    public WeatherClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<string> GetForecastAsync(string city, CancellationToken ct)
    {
        var response = await _http.GetAsync($"/forecast/{city}", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }
}

public static class HttpClientRegistration
{
    // Standard registration: typed client + base address + sensible timeout.
    public static IServiceCollection AddPlainWeatherClient(this IServiceCollection services)
    {
        services.AddHttpClient<WeatherClient>(c =>
        {
            c.BaseAddress = new Uri("https://api.weather.example/");
            c.Timeout = TimeSpan.FromSeconds(10);
        });
        return services;
    }

    // Resilient: standard pipeline (retry + circuit breaker + timeout) via
    // Microsoft.Extensions.Http.Resilience (which wraps Polly v8).
    public static IServiceCollection AddResilientWeatherClient(this IServiceCollection services)
    {
        services.AddHttpClient<WeatherClient>(c =>
        {
            c.BaseAddress = new Uri("https://api.weather.example/");
            c.Timeout = TimeSpan.FromSeconds(10);
        })
        .AddStandardResilienceHandler(options =>
        {
            // Retry: up to 3 attempts on transient failures (5xx, 408, network errors).
            options.Retry.MaxRetryAttempts = 3;
            options.Retry.Delay = TimeSpan.FromMilliseconds(200);
            options.Retry.BackoffType = DelayBackoffType.Exponential;
            options.Retry.UseJitter = true;

            // Circuit breaker: open after 50% failure rate over a 30s sample with
            // a minimum of 10 calls. Stays open for 5 seconds before half-open.
            options.CircuitBreaker.FailureRatio = 0.5;
            options.CircuitBreaker.MinimumThroughput = 10;
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
            options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(5);

            // Per-attempt timeout (each individual try has its own deadline).
            options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);

            // Total request timeout — the entire pipeline (retries + breaker) must finish here.
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(15);
        });

        return services;
    }
}
