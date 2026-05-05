---
id: patterns-dsa-perf/022-circuit-breaker-polly
title: "Circuit breaker pattern with Polly — protect downstream services from cascading failures"
topic: patterns-dsa-perf
subtopic: resilience
difficulty: senior
companies: []
tags: [polly, circuit-breaker, resilience, retry, distributed]
estimated_minutes: 25
---

## Problem

Senior/Lead interview question:

> "Explain the Circuit Breaker pattern. How would you implement it using Polly in .NET?"

Your service calls a downstream API. The downstream is currently down. Without protection, every incoming request piles onto the dead downstream — wasting threads, exhausting connection pools, and turning a localised outage into a cascading failure.

Build a `ResilientClient` that wraps a flaky service in a Polly **circuit breaker**:

- After **3 consecutive failures**, the circuit *opens*. Subsequent calls short-circuit immediately with `BrokenCircuitException` — no downstream call.
- After 1 second, the circuit goes *half-open*. The next call is allowed through as a trial.
- If the trial succeeds → circuit closes (back to normal).
- If the trial fails → circuit reopens for another break period.

## Clarifying Questions

- What's the failure criterion — every exception, or specific HTTP status codes?
- Per-service circuit, or per-endpoint? (Usually per-endpoint to isolate failures.)
- What's the appropriate break duration — 1s, 30s, 5m? Depends on downstream recovery characteristics.
- Should the circuit be shared across instances or per-instance? (Per-instance is the default and usually fine; shared via Redis is a senior-level refinement.)

## Solution

```csharp
public class ResilientClient
{
    private readonly ResiliencePipeline _pipeline;

    public ResilientClient(FlakyService service)
    {
        _pipeline = new ResiliencePipelineBuilder()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 1.0,                            // 100 % must fail
                MinimumThroughput = 3,                          // ...within at least 3 calls
                SamplingDuration = TimeSpan.FromSeconds(30),    // ...over a 30s window
                BreakDuration = TimeSpan.FromSeconds(1),        // open for 1s before half-open
                ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>()
            })
            .Build();
    }

    public Task<string> CallAsync(CancellationToken ct = default) =>
        _pipeline.ExecuteAsync(token => svc.CallAsync(token), ct).AsTask();
}
```

## Walkthrough

### The three states

```text
                    failures hit threshold
        ┌──────────────────────────────────────┐
        ↓                                      │
    ┌────────┐   N consecutive failures   ┌────────┐
    │ CLOSED │ ─────────────────────────→ │  OPEN  │
    └────────┘                            └────────┘
        ↑                                      │
        │ trial succeeds                       │ break duration elapses
        │                                      │
        │                                      ↓
        │              trial fails       ┌──────────┐
        └─────────  ←──────────────────  │HALF-OPEN │
                                         └──────────┘
```

- **Closed**: normal operation. Calls flow through; failures count toward the threshold.
- **Open**: short-circuited. Calls fail fast with `BrokenCircuitException` *without* touching the downstream. Saves thread/connection resources during an outage.
- **Half-open**: probing. Exactly one call is allowed through. Success → close. Failure → reopen.

### Why "fail fast" matters

Without a breaker, every request to a dead downstream:

1. Opens a connection (or pulls from pool).
2. Sends the request.
3. Waits for the timeout (often 30+ seconds by default).
4. Throws.

With 100 req/s arriving at a dead service, you've burned 3000 thread-seconds in 30 seconds. Connection pools exhaust. Threads block on I/O. Now the upstream service starts failing too — the cascade is in motion.

The circuit breaker turns 30-second timeouts into instant failures the moment the breaker opens. The upstream stays healthy; clients get a fast, clear error.

### Failure detection — `ShouldHandle`

You decide what counts as a failure:

```csharp
ShouldHandle = new PredicateBuilder()
    .Handle<HttpRequestException>()                 // any HTTP failure
    .Handle<TimeoutException>()                      // timeouts
    .Handle<BrokenCircuitException>(ex => false),    // ignore the breaker's own throw
```

Don't include `OperationCanceledException` — caller cancellations aren't downstream failures.

### Threshold tuning — `FailureRatio` + `MinimumThroughput` + `SamplingDuration`

Polly v8 uses a **failure ratio** within a sampling window:

```csharp
FailureRatio = 0.5,                                 // 50 % failures
MinimumThroughput = 10,                              // ...at least 10 calls
SamplingDuration = TimeSpan.FromSeconds(60),         // ...over 60 seconds
```

Translates to: "if at least 10 calls happened in the last 60 seconds AND ≥ 50 % of them failed → trip."

The `MinimumThroughput` guard prevents tripping on low traffic where one fluke failure is 100 %. A high-traffic endpoint can use lower thresholds (5 % failure of 1000 calls) and react faster.

### `BreakDuration` — how long to stay open

Trade-off:

- **Too short**: the breaker reopens before the downstream recovers; thrashing.
- **Too long**: clients see failures even after the downstream is healthy.

Typical values: 5–60 seconds for transient failures (network blips, timeouts), longer for heavy outages (5+ minutes for a dead instance).

Watch the downstream's restart / recovery time. If it takes 30 seconds to fail over, set break ≥ 60 seconds.

### Combining with retry

Circuit breaker and retry compose; the order matters.

```csharp
new ResiliencePipelineBuilder()
    .AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 3, ... })
    .AddCircuitBreaker(new CircuitBreakerStrategyOptions { ... })
    .Build();
```

Pipeline order is **outermost first**. So the retry sees `BrokenCircuitException` from the breaker and (correctly) does not retry it (retrying a known-open circuit is pointless). Conversely, if you put the breaker outside, every retry counts toward the failure threshold — usually not what you want.

The right composition for HTTP:

```text
[Outer]   Timeout (overall budget)
          └─ Retry (per attempt)
              └─ Circuit Breaker (per dependency)
                  └─ Bulkhead (concurrency cap)
                      └─ HttpClient
```

### Per-instance vs shared circuits

Each app instance has its own breaker by default. Means:

- Instance A's breaker opens; instance B still tries.
- Until B's breaker also trips (independently), the downstream still gets traffic.

For tighter coordination, share state via Redis (libraries like `Polly.Caching.Redis` or custom IAsyncPolicy hooks). Adds complexity; rarely worth it for typical workloads where per-instance trips converge fast.

### Observability is the missing piece

A breaker that silently opens and closes is useless. Wire callbacks:

```csharp
OnOpened    = args => { _log.Warn("Circuit opened: {ex}", args.Outcome.Exception); ... }
OnClosed    = args => { _log.Info("Circuit closed"); ... }
OnHalfOpened = args => { _log.Info("Circuit half-open trial"); ... }
```

Emit metrics (Prometheus counters) on each transition. Operators need to see when circuits trip — that's a leading indicator of a downstream outage.

### Polly v8 vs v7

The kata uses **Polly v8's** `ResiliencePipeline` API (newer, allocation-light). V7's `IAsyncPolicy<T>.ExecuteAsync` API still works but is in maintenance mode. New code should use v8.

The migration is straightforward — most concepts map 1:1; v8 splits builder configuration into separate `*StrategyOptions` records.

## Tradeoffs

- **Circuit breaker is mandatory for any external dependency** in production. The cost (~1 µs per call) is negligible compared to the protection.
- **Per-dependency circuits** isolate failures. One downstream's bad day doesn't trip the breaker on another.
- **Retry without breaker** amplifies load during failures — exactly when downstream needs less load.
- **Breaker without timeouts** still wastes threads on slow-but-not-failing calls. Combine with timeout policy.
- **Shared circuit state** (Redis-backed) helps coordinate trips across instances but is rarely worth the operational cost.

## Alternatives

1. **Polly v7's `Policy.HandleResult<T>(...).CircuitBreakerAsync(...)`** — older API, same idea.
2. **`Microsoft.Extensions.Http.Resilience`** (.NET 8+) — opinionated wrapper around Polly v8 for `HttpClient`. Use it for HTTP scenarios.
3. **Service mesh** (Linkerd, Istio) — circuit breaking at the network layer. Right when you have a polyglot fleet and want consistent policy.
4. **Hystrix.NET** (deprecated) — early port of Netflix Hystrix; superseded by Polly.
5. **Custom hand-rolled** — for very specific semantics (probabilistic trip, weighted failures). Rarely better than Polly for production code.

## Follow-up Questions

- What's the difference between a circuit breaker and a bulkhead? When do you need both?
- Polly's `BrokenCircuitException` is thrown when the circuit is open. How does this interact with EF Core's retry policies?
- Why is per-endpoint circuit breaking better than one global breaker for the whole service?
- An incoming request causes the breaker to open mid-call. What happens to the in-flight call?
- How do you simulate breaker behaviour in unit tests without timing dependencies?

## Common Mistakes

- One breaker for the entire app — a slow database trips the breaker, blocking unrelated calls.
- Retry *outside* the breaker — every retry counts toward the failure threshold; you trip 3× faster.
- No `OnOpened` callback — operators can't see breaker state in production.
- `BreakDuration` too short — thrashes between open and closed during a partial outage.
- Including non-failure exceptions in `ShouldHandle` — `OperationCanceledException` from caller cancels causes false trips.
- No timeout policy alongside — slow calls saturate threads even with a healthy circuit.
