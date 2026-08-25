---
id: architecture/010-thundering-herd-cache
title: "Thundering herd in caches: request coalescing, jitter, probabilistic early refresh"
topic: architecture
subtopic: caching
difficulty: senior
companies: []
tags: [cache, thundering-herd, stampede, xfetch, coalescing]
estimated_minutes: 25
---

## Problem

Architect-level question:

> "What is the thundering herd problem in caching, and what advanced strategies (like probabilistic early expiration) mitigate it?"

A popular cache key expires. Suddenly **all concurrent requests** miss simultaneously. They all hit the origin database. The DB chokes. Cache rebuilds, but during the second of recovery, you've lost capacity.

Build three cache implementations to compare:

1. **Naive.** Every concurrent miss fetches independently. Demonstrates the problem.
2. **Coalesced.** Concurrent misses for the same key share one in-flight fetch.
3. **XFetch (probabilistic early refresh)**: refreshes proactively before strict expiry, smoothing load.

## Clarifying Questions

- Single-instance cache or distributed (Redis)?
- Is the recompute cost high (ML inference, complex DB query) or low (simple lookup)?
- Are there many hot keys, or one or two extremely popular ones?
- Is stale-while-revalidate acceptable? (Returning slightly old data while a refresh runs.)

## Solution

```csharp
// Coalesced: at most one fetch per key in flight.
public Task<T> GetOrFetchAsync(string key, TimeSpan ttl, Func<Task<T>> fetch, DateTimeOffset now)
{
    lock (_gate)
    {
        if (_store.TryGetValue(key, out var existing) && !existing.IsExpired(now))
            return Task.FromResult(existing.Value);

        if (_inFlight.TryGetValue(key, out var pending))
            return pending;     // join the in-flight fetch

        var task = FetchAndStoreAsync(key, ttl, fetch, now);
        _inFlight[key] = task;
        return task;
    }
}

// XFetch: probabilistic early refresh formula.
public bool ShouldEarlyRefresh(DateTimeOffset now, double beta, double computeCost, Random rng)
{
    if (now >= ExpiresAt) return true;
    var remaining = (ExpiresAt - now).TotalSeconds;
    var probability = computeCost * beta * Math.Log(rng.NextDouble());
    return -probability >= remaining;
}
```

## Walkthrough

### What "thundering herd" means

A thundering herd happens when many waiters wake up at the same time, all trying to do the same expensive thing. In caches, the trigger is a popular key's expiry:

```text
T = 0:    cache has key "user:42" with 60s TTL.
T = 60:   cache.Get("user:42") → expired → all 100 concurrent requests miss.
          → all 100 hit the DB simultaneously.
          → DB sees 100 simultaneous identical queries.
          → DB latency spikes; cascading failures.
T = 60.5: first fetch completes; cache repopulated.
          But other 99 already issued their queries; wasted load.
```

The DB doesn't care about most of those 99: they're identical to the first one. But the DB is now wasting CPU on all 100, when it could have served other unrelated traffic.

The same problem appears in:
- Cache invalidation events (a deploy clears all caches; first request after restart).
- Wave-aligned TTLs (every key set at startup expires together).
- Rebalancing events (servers added; their caches start cold).

### Three mitigations, in order of simplicity

#### 1. TTL jitter: simplest

Every cache write adds a small random delta to the TTL:

```csharp
var actualTtl = ttl + TimeSpan.FromSeconds(_rng.Next(-30, 30));
```

A bunch of keys created at startup with 60s TTL would otherwise all expire at second 60. With ±30s jitter, expiry spreads from second 30 to second 90. The "herd" thins out across a 60-second window.

Cheap, no extra infrastructure. Doesn't help when the herd is already converged on one key; it helps prevent simultaneous expiries across many keys.

#### 2. Request coalescing: the single-key fix

When a cache miss triggers a fetch, **subsequent misses for the same key should wait for the in-flight fetch instead of starting their own**:

```csharp
var inFlight = _inFlight.TryGetValue(key, out var task) ? task : StartFetch(key);
```

The first caller starts the fetch and stores the `Task<T>` in a dictionary. Concurrent callers find the same task and `await` it. When it completes, all of them get the result; only one DB query ran.

The kata's `Coalesced_cache_collapses_concurrent_misses_to_one_fetch` test demonstrates: 50 concurrent callers → 1 fetch.

This is the primary defence for **per-key thundering herd**. Implementations:

- **In-process**: `Dictionary<string, Task<T>>` (the kata's pattern).
- **Distributed**: distributed lock per key (Redis `SET NX`) so only one instance of one server fetches; others wait for the result to populate.

`LazyCache` (NuGet) and `HybridCache` (.NET 9) implement this as a built-in.

#### 3. Probabilistic early refresh (XFetch)

Coalescing reduces the herd's *peak* but the herd still happens at expiry. XFetch (Vattani et al., 2015) preempts: as the cache approaches expiry, occasionally refresh **proactively** while the entry is still valid. Most reads serve from cache; one lucky read triggers a fresh fetch in the background.

The formula:

```text
should_refresh = -computeCost × β × ln(random) ≥ remainingTtl
```

Where:
- `computeCost` is the typical fetch latency.
- `remainingTtl` is how long the current entry is still valid.
- `β` (beta) tunes aggressiveness: higher β refreshes earlier.
- `ln(random())` produces a value heavily weighted toward 0 (when `random` is near 1) and large negative (when `random` is near 0).

As `remaining` shrinks, the probability of "refresh now" rises. By expiry, refresh is virtually certain. But unlike strict TTL, the actual refresh time is randomly distributed across the last X seconds, so concurrent callers don't all converge on it.

```text
t = ttl - 5 seconds:  refresh probability ≈ 0.01
t = ttl - 1 second:   refresh probability ≈ 0.30
t = ttl:              refresh probability = 1.00 (definitely refresh)
```

In practice, XFetch is rarely worth implementing if you already have request coalescing. The combination of coalescing + jitter handles the vast majority of cases. XFetch is the "extra mile" for very high-cost recomputes (ML, complex aggregations).

### Stale-while-revalidate: the practical alternative

A simpler version of XFetch: when the cache is still fresh, return it. When it's stale-but-not-too-old, return the stale value AND trigger a background refresh:

```text
< TTL:          fresh → serve cached
TTL .. TTL+X:   stale → serve cached AND start refresh in background
> TTL+X:        too old → block-fetch
```

This is the HTTP `Cache-Control: stale-while-revalidate` semantic. Easier to reason about than XFetch's probabilistic math; same load-smoothing benefit.

In .NET: ASP.NET Core's `OutputCaching` and `HybridCache` (.NET 9) support this directly.

### When the cache itself is distributed (Redis)

For multi-instance services with shared Redis:

- **Coalescing across instances** requires a distributed lock. Redis `SET NX EX 30` claims the key; loser waits.
- **XFetch** still works: each instance independently rolls the dice.
- **Jitter** must be set when writing: once a key has a TTL, all readers see the same expiry.

Frameworks: `StackExchange.Redis` for the client, `RedLock.net` for distributed locks, `LazyCache` for in-process, `Microsoft.Extensions.Caching.Hybrid` (Hybrid Cache) combines L1 + L2 with stampede protection in .NET 9.

### Cost: per-key state

Coalescing maintains an `_inFlight` dictionary entry per active fetch. For 1M unique keys, this is bounded only by concurrent fetches (typically thousands at most). XFetch needs to know `computeCost` per key, usually approximated globally, sometimes tracked per-key.

The memory overhead is negligible compared to the saved DB load.

### What this doesn't solve

- **Cold cache after restart**: first request to every key still pays the full cost. Solutions: warm-up scripts, gradual rollout, shadowing reads to populate before traffic shifts.
- **Cache invalidation cascades**: deleting a key triggers misses for everything that referenced it. Solutions: graceful eviction, cache-on-write patterns.
- **Memory pressure evictions**: LRU eviction during heavy load can mass-expire popular keys. Use bounded caches with size limits and monitor eviction rates.

### Production stack picks for .NET

| Need | Tool |
|---|---|
| In-process cache with coalescing | `LazyCache`, or `HybridCache` (.NET 9) |
| Distributed cache | `IDistributedCache` + Redis |
| Hybrid (L1 + L2) | `HybridCache` (.NET 9): has stampede protection built in |
| Output caching at HTTP layer | `AddOutputCache` (.NET 7+) |

For new code in .NET 9, **`HybridCache` is the answer**; it bundles L1, L2, coalescing, and stale-while-revalidate.

## Tradeoffs

These three mitigations are not alternatives. They defend against different herds, and the cheap ones do most of the work.

Coalescing goes in first because it attacks the actual problem. Fifty concurrent misses on one key collapse to one fetch, with the other forty-nine awaiting the same `Task<T>`. The cost is a dictionary entry per in-flight fetch, bounded by concurrency rather than by key count, so a million-key cache still holds a few thousand entries at peak. Nothing else here has that ratio of benefit to code.

Jitter solves a different herd and costs one line. Coalescing does nothing when a thousand distinct keys were written at startup with the same 60-second TTL, because those are a thousand different fetches. A random delta of ±30 seconds spreads those expiries across a 60-second window. Add it whenever keys get populated in bulk.

XFetch buys smoothness and charges complexity. With coalescing in place the herd at expiry is already one fetch, so the remaining problem is that this fetch is a latency spike for whoever triggers it. Probabilistic early refresh moves it to a random point before expiry, which earns its keep when a recompute is an ML inference or a heavy aggregation, and is over-engineering when it is a keyed row lookup. Stale-while-revalidate reaches most of the same benefit with semantics you can explain to a colleague in one sentence.

Distributed coalescing is where the economics shift. In-process, joining an in-flight task is free. Across instances it needs a Redis `SET NX` on every miss, so you have added a network round-trip to the miss path to save a database round-trip. Good trade when the origin query is expensive, bad one when it is not.

Pre-warming outranks all of it for a known-hot key set, because none of these help a cold cache after a restart. The first request to every key pays full price no matter how well you handle the second through the fiftieth.

## Alternatives

1. **`HybridCache`** (.NET 9): built-in coalescing + L1/L2.
2. **Output Caching** with `vary-by` keys: push the cache to the HTTP layer.
3. **Cache-on-write.** Populate cache when the source is written; eliminates miss path.
4. **Background refresh job.** Refresh popular keys on a schedule independently of reads.
5. **Read-through proxies** (Varnish, ATS): separate the cache from the app entirely.

## Follow-up Questions

- Why doesn't request coalescing hurt latency? (The first caller pays the same; subsequent callers wait for the same result they'd have waited for.)
- For Redis-backed caches, where does coalescing happen? (At the application; Redis itself doesn't coalesce.)
- The cache's TTL is 60s. The DB query takes 30s. What problem do you have? (Up to 30s of stampede during the rebuild window.)
- Why does HTTP `stale-while-revalidate` work without explicit coalescing? (CDN / proxy layer coalesces upstream requests for the same URL.)
- For 1 million unique cache keys, what's the bottleneck of in-process coalescing?

## Common Mistakes

- **No coalescing.** First cache miss triggers stampede.
- **Synchronised TTLs.** Many keys expire simultaneously without jitter.
- **Coalescing without timeout.** Slow fetch hangs all waiters.
- **In-process coalescing for multi-instance.** Each instance still stampedes the DB independently. Need distributed locks.
- **Stale serving with no refresh.** Eventually serves indefinitely-old data.
- **Aggressive XFetch beta.** Refreshes too often; defeats the cache.
