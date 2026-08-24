---
id: "phase-10/003-throttling-and-rate-limiting"
title: "Bounding Concurrency Before It Bounds You"
phase: 10
sequence: 3
difficulty: "intermediate"
tags: ["throttling", "rate-limiting", "semaphoreslim", "resilience"]
prerequisites: ["phase-10/002-channels"]
estimated_minutes: 13
---

## Concept

`await Task.WhenAll(items.Select(ProcessAsync))` starts **every** item at once. For ten items
that is fine. For ten thousand it opens ten thousand sockets, exhausts the connection pool,
and gets you rate-limited by the service you are calling — or takes it down.

There are three distinct limits, and they are not interchangeable:

- **Concurrency limit** — at most N in flight at once. `SemaphoreSlim`,
  `Parallel.ForEachAsync`, or a bounded channel with N consumers.
- **Rate limit** — at most N per second, regardless of duration.
  `System.Threading.RateLimiting` (token bucket, sliding window, fixed window).
- **Queue limit** — at most N waiting. Without one, a concurrency limit just moves the
  unbounded growth into the wait queue.

You usually need all three, and the third is the one people forget.

## Key Insight

> A concurrency limit without a queue limit is not a limit. The work still accumulates —
> now in memory, invisibly, instead of at the remote service.

## Experiment

> The rate limiter needs one package:
> `dotnet add package System.Threading.RateLimiting`

```csharp
using System.Diagnostics;
using System.Threading.RateLimiting;

var inFlight = 0; var peak = 0;
async Task<int> CallAsync(int i)
{
    var now = Interlocked.Increment(ref inFlight);
    int old; while ((old = Volatile.Read(ref peak)) < now && Interlocked.CompareExchange(ref peak, now, old) != old) { }
    await Task.Delay(50);
    Interlocked.Decrement(ref inFlight);
    return i;
}

// 1. Unbounded — everything starts at once.
peak = 0;
var sw = Stopwatch.StartNew();
await Task.WhenAll(Enumerable.Range(0, 200).Select(CallAsync));
Console.WriteLine($"unbounded WhenAll      : {sw.ElapsedMilliseconds,5} ms  peak concurrency {peak}");

// 2. SemaphoreSlim — the explicit gate.
peak = 0;
var gate = new SemaphoreSlim(8);
sw.Restart();
await Task.WhenAll(Enumerable.Range(0, 200).Select(async i =>
{
    await gate.WaitAsync();
    try { return await CallAsync(i); } finally { gate.Release(); }
}));
Console.WriteLine($"SemaphoreSlim(8)       : {sw.ElapsedMilliseconds,5} ms  peak concurrency {peak}");

// 3. Parallel.ForEachAsync — the same thing, built in.
peak = 0;
sw.Restart();
await Parallel.ForEachAsync(Enumerable.Range(0, 200),
    new ParallelOptions { MaxDegreeOfParallelism = 8 },
    async (i, ct) => await CallAsync(i));
Console.WriteLine($"ForEachAsync(MaxDop=8) : {sw.ElapsedMilliseconds,5} ms  peak concurrency {peak}");

// 4. A rate limiter — N per second, not N at once.
using var limiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
{
    TokenLimit = 10, TokensPerPeriod = 10, ReplenishmentPeriod = TimeSpan.FromSeconds(1),
    QueueLimit = 50, QueueProcessingOrder = QueueProcessingOrder.OldestFirst
});

sw.Restart();
var accepted = 0; var rejected = 0;
await Task.WhenAll(Enumerable.Range(0, 40).Select(async i =>
{
    using var lease = await limiter.AcquireAsync(1);
    if (lease.IsAcquired) { Interlocked.Increment(ref accepted); await CallAsync(i); }
    else Interlocked.Increment(ref rejected);
}));
Console.WriteLine($"token bucket 10/s      : {sw.ElapsedMilliseconds,5} ms  accepted {accepted}, rejected {rejected}");
```

## Expected Output

```
unbounded WhenAll      :    63 ms  peak concurrency 200
SemaphoreSlim(8)       :  1262 ms  peak concurrency 8
ForEachAsync(MaxDop=8) :  1271 ms  peak concurrency 8
token bucket 10/s      :  3051 ms  accepted 40, rejected 0
```

The unbounded version was by far the fastest — which is exactly why it is tempting and
exactly why it is dangerous. Two hundred simultaneous calls is a decision you made by
accident. The bounded versions are slower and survivable.

## Challenge

1. Drop `QueueLimit` to 5 in the rate limiter and re-run. Some leases now fail to acquire.
   What HTTP status should a rejected lease map to, and what header should accompany it?
2. Replace the semaphore with a bounded `Channel<int>` plus 8 consumer tasks. Compare the
   memory profile when 100,000 items arrive at once.
3. Combine a concurrency limit with a per-host limit: 8 total, but at most 2 per remote host.
   Where do you put the second gate?

## Deep Dive

**`HttpClient` already has one of these and you probably have not set it.**
`SocketsHttpHandler.MaxConnectionsPerServer` defaults to `int.MaxValue` on .NET Core, so the
transport imposes no limit at all. Setting it gives you connection-level throttling for free
and is one line in your `IHttpClientFactory` registration.

**Where to put the limit** is the design question. Limiting at the *caller* protects the
remote service; limiting at the *server's ingress* protects yourself. ASP.NET Core's
`AddRateLimiter` middleware does the second, with per-endpoint and per-partition policies
(partition by API key, tenant, or IP), and it returns 429 with `Retry-After` for you.

**Backpressure versus rejection.** A queue with a limit must decide what happens when it is
full. Rejecting fast (429) is usually right for user-facing traffic — a slow success is worse
than a quick "try again". Waiting is right for internal batch pipelines, where nobody is
watching a clock. Choose deliberately; the default of "wait forever" is a decision too.

**Retries interact badly with limits.** A retry policy layered over a throttle can amplify a
partial outage into a full one: every failure produces three more requests. Combine retries
with a circuit breaker and jittered exponential backoff — Polly's
`ResiliencePipelineBuilder` composes rate limiting, retry, circuit breaking, and timeout in
the correct order.

## Common Mistakes

- **`Task.WhenAll` over an unbounded collection.** The concurrency is however many items you
  happened to have.
- **A concurrency limit with an unbounded queue.** The growth just moved.
- **Retry without backoff or a breaker.** Amplifies outages.
- **Rate-limiting per process in a multi-instance deployment.** Ten pods with a 10/s limiter
  is a 100/s limiter.
- **Not setting `MaxConnectionsPerServer`.** The default is effectively unlimited.
