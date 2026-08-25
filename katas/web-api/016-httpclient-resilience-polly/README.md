---
id: web-api/016-httpclient-resilience-polly
title: "HttpClient + IHttpClientFactory: typed clients with retry, circuit breaker, timeout"
topic: web-api
subtopic: integration
difficulty: mid
companies: []
tags: [httpclient, ihttpclientfactory, polly, retry, circuit-breaker, resilience]
estimated_minutes: 22
---

## Problem

Junior / Mid interview question:

> "How would you call another REST API from C# in production code?"

Build:

1. A **typed client** (`WeatherClient`) registered via `IHttpClientFactory`.
2. A **resilient pipeline** with retry, circuit breaker, and per-attempt + total timeouts using `Microsoft.Extensions.Http.Resilience` (the Polly v8 wrapper that ships with .NET 8+).

Then explain why `new HttpClient()` per request is wrong, and what the standard resilience defaults look like.

## Clarifying Questions

- Is the downstream owned by us (we control its SLO) or third-party (must accept its limits)?
- Are calls idempotent? Affects whether retry is safe.
- What's the per-call deadline: sub-second or seconds?
- Is per-customer throttling needed, or fleet-wide?

## Solution

```csharp
public class WeatherClient
{
    private readonly HttpClient _http;
    public WeatherClient(HttpClient http) => _http = http;

    public async Task<string> GetForecastAsync(string city, CancellationToken ct)
    {
        var response = await _http.GetAsync($"/forecast/{city}", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }
}

// Registration with full resilience pipeline.
services.AddHttpClient<WeatherClient>(c =>
{
    c.BaseAddress = new Uri("https://api.weather.example/");
    c.Timeout = TimeSpan.FromSeconds(10);
})
.AddStandardResilienceHandler(options =>
{
    options.Retry.MaxRetryAttempts = 3;
    options.Retry.BackoffType = DelayBackoffType.Exponential;
    options.Retry.UseJitter = true;
    options.CircuitBreaker.FailureRatio = 0.5;
    options.CircuitBreaker.MinimumThroughput = 10;
    options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(5);
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(15);
});
```

## Walkthrough

### Why not `new HttpClient()` everywhere

`HttpClient` is a heavy object that owns:

- A connection pool (TCP + TLS).
- DNS resolution caches.
- Per-host HTTP/2 frames.

Creating a new one per request:

- **Exhausts socket ports** under load: each instance opens its own connections; closed sockets sit in TIME_WAIT for ~2 minutes.
- **Loses DNS pinning.** If the downstream's IP changes, you don't pick up the change for ages.
- **Wastes TLS handshakes.** Every call pays the cost.

The "fix everywhere" was once "make HttpClient a singleton". That has its own problem: DNS changes are pinned forever. The right answer is `IHttpClientFactory`:

```csharp
services.AddHttpClient<WeatherClient>(...);
// Inject WeatherClient (typed); the factory manages HttpMessageHandler lifetimes
// and rotates them every 2 minutes for DNS freshness.
```

### Three flavours of HttpClient registration

```csharp
// 1. Named: string identifier; resolve via IHttpClientFactory.CreateClient("name").
services.AddHttpClient("weather", c => c.BaseAddress = new Uri(...));

// 2. Typed: strongly-typed wrapper class. The kata's pattern.
services.AddHttpClient<WeatherClient>(c => c.BaseAddress = new Uri(...));

// 3. Fluent (uncommon): direct lambdas without a wrapper class.
```

**Typed clients** are the modern idiom. The factory injects an `HttpClient` configured for that downstream into your typed client's constructor. The typed client gives a domain-shaped surface (`GetForecastAsync(city)`) instead of leaking `HttpClient` into business code.

### The resilience pipeline: what each piece does

```text
[ Caller ] → ┌──────────────┐
             │ TotalTimeout │  Caps the entire pipeline (retries + breaker)
             └──┬───────────┘
                ↓
             ┌──────────────┐
             │   Retry      │  N retries on transient failures with backoff
             └──┬───────────┘
                ↓
             ┌──────────────┐
             │CircuitBreaker│  Fails fast when downstream is unhealthy
             └──┬───────────┘
                ↓
             ┌──────────────┐
             │AttemptTimeout│  Per-attempt deadline
             └──┬───────────┘
                ↓
             ┌──────────────┐
             │    Send      │  Actual HTTP call
             └──────────────┘
```

The **standard resilience handler** (`AddStandardResilienceHandler`) wires up all four with sensible defaults. You tune via the options object.

### What "transient" means for retry

The handler retries on:

- **HTTP 5xx**: 500, 502, 503, 504.
- **HTTP 408 Request Timeout**.
- **`HttpRequestException`**: connection refused, DNS failures, transient network errors.
- **`TimeoutRejectedException`**: from the per-attempt timeout.

It does NOT retry on:

- **HTTP 4xx**: bad request, unauthorized, forbidden, not found. These won't change on retry.
- **HTTP 200**: success.
- **`OperationCanceledException`** from caller cancellation.

For non-idempotent operations (POST that creates resources), you should disable retry or pair with idempotency keys (see `web-api/009`).

### Why retry alone makes things worse

A flaky downstream is overloaded. Without resilience:

```text
Client → Server: 503
Client retry → Server: 503     ← same load, more load
Client retry → Server: 503
```

Retry **multiplies** the load on a struggling downstream. The breaker is the cure: after N consecutive failures, the breaker **opens** and short-circuits without sending requests for a break period. Downstream gets to recover.

```text
After breaker opens:
Client → [breaker open] → fail fast (no HTTP call)
Client → [breaker open] → fail fast
... 5 seconds pass, breaker half-opens
Client → trial call → success → breaker closes → normal flow resumes
```

See `patterns-dsa-perf/022-circuit-breaker-polly` for the breaker mechanics in depth.

### Per-attempt vs total timeout

```text
TotalRequestTimeout = 15s        ← max for the whole pipeline
  └─ Retry (3 attempts)
       └─ AttemptTimeout = 3s    ← max per attempt
```

If retries take 3s + 3s + 3s = 9s with 200ms backoff, total is ~9.6s: well within 15s. If a single attempt hangs at the network level for 30s, AttemptTimeout cuts it at 3s and a retry kicks in.

Without per-attempt timeout, a single hung request can consume the entire budget and starve retries.

### Backoff strategy

```text
Linear:        delay × attempt   = 200ms, 400ms, 600ms
Exponential:   delay × 2^attempt = 200ms, 400ms, 800ms, 1.6s
+ Jitter: random ±50% of the above
```

**Jitter** breaks the synchronisation problem: without jitter, 1000 clients all retry at the same instant after the first failure. With jitter, retries spread across a window, smoothing load.

Default for the standard handler: exponential with jitter. Reasonable for most cases.

### Per-environment configuration

In production, externalise the resilience options:

```json
// appsettings.Production.json
{
  "WeatherClient": {
    "Retry": { "MaxRetryAttempts": 5 },
    "CircuitBreaker": { "BreakDuration": "00:00:30" }
  }
}
```

```csharp
services.AddHttpClient<WeatherClient>(c => ...)
    .AddStandardResilienceHandler()
    .Configure<HttpStandardResilienceOptions>(builder.Configuration.GetSection("WeatherClient"));
```

Tuning resilience without redeploying: flatten by config key.

### Telemetry

The standard handler emits OpenTelemetry traces and metrics:

- `Polly.Retry.attempts`: counter per retry.
- `Polly.CircuitBreaker.state`: gauge for breaker state changes.
- HTTP request duration, status, and exception details.

These show up in Application Insights / Datadog / Grafana automatically when OpenTelemetry is wired.

### Common ways teams get this wrong

- **`new HttpClient()` per request**: socket exhaustion under load.
- **Singleton HttpClient**: works but DNS changes don't propagate.
- **Retry POST without idempotency**: duplicate orders, double charges.
- **Tiny per-attempt timeout**: legitimate slow responses fail.
- **Huge total timeout**: caller's request budget consumed by one slow call.
- **No circuit breaker**: retries amplify the outage.

## Tradeoffs

`IHttpClientFactory` is not a style preference, because both alternatives are broken in a specific way. A new `HttpClient` per request opens its own connection pool and leaves sockets in TIME_WAIT for roughly two minutes, which exhausts ports under load. A singleton fixes that and pins DNS forever, so a downstream IP change goes unnoticed until restart. The factory rotates handlers every two minutes and is the only option that gets both.

Retry without a circuit breaker makes outages worse, and this is the sentence to say out loud in an interview. Three retries against a struggling downstream is four times the load at precisely the wrong moment. The breaker converts retry from an amplifier into a mitigation: once the failure ratio crosses the threshold it stops sending anything for the break duration and the downstream gets room to recover. Jitter does the same job across clients. Without it a thousand callers that failed together retry in the same instant, and the recovery attempt is itself a thundering herd. Ship retry with both, or ship neither.

The two timeouts do different jobs and you need both. `AttemptTimeout` at 3 s cuts a single hung connection so a retry can happen at all; without it one stalled attempt eats the whole budget and no retry ever runs. `TotalRequestTimeout` at 15 s caps everything including backoff, so the caller's own deadline stays meaningful. Three attempts at 3 s plus jittered backoff lands near 9.6 s, comfortably inside 15.

Retry safety is a property of the operation, not of the client. The handler retries 5xx, 408, and connection failures, and deliberately not 4xx, because a 401 will still be a 401. That default is right for GET and dangerous for a POST that creates an order, where retrying a request that actually succeeded produces a duplicate. Non-idempotent calls need retry disabled or an idempotency key.

The one place to skip the pipeline is a fast internal service on the local network, where the added tail latency outweighs a flake rate near zero. Anything crossing an organisational boundary flakes eventually.

## Alternatives

1. **Manual Polly v8 `ResiliencePipelineBuilder`**: full control, more code.
2. **Polly v7 `IAsyncPolicy<HttpResponseMessage>`**: older API, in maintenance mode.
3. **API gateway / service mesh.** Handle resilience at the edge (Envoy, Istio); apps stay simple.
4. **gRPC retry policies.** Service-mesh-aware, declared in `.proto`.

## Follow-up Questions

- Why is retrying a POST dangerous? When IS it safe?
- What's the difference between `MinimumThroughput` and `MaxRetryAttempts`?
- The downstream returns 429 with a `Retry-After` header. Does the standard handler honour it?
- For 100k req/s, what's the cost of the resilience handler vs raw HttpClient?
- A circuit opens; tests fail because downstream is mocked to fail. What's the test strategy?

## Common Mistakes

- **`new HttpClient()` outside DI.** Sockets exhaust under load.
- **Retry on 4xx.** Won't help; retries waste budget.
- **No per-attempt timeout.** Single hung call consumes the total budget.
- **Same retry policy for all calls.** Read-heavy retries OK; write-heavy retries dangerous without idempotency.
- **Breaker without observability.** Silent outages.
- **Pipeline ordering.** Retry outside Breaker means each retry counts toward the breaker's failure quota; usually wrong.
