---
id: web-api/007-distributed-caching
title: "In-memory vs distributed cache — and how to stop the cache stampede"
topic: web-api
subtopic: caching
difficulty: mid
companies: []
tags: [cache, redis, stampede, imemorycache, idistributedcache]
estimated_minutes: 25
---

## Problem

Two production-shaped Mid-level interview asks:

1. **In-memory caching vs distributed caching (e.g., Redis) — what's the difference, and when do you use each?**
2. **What is cache stampede, and how do you stop it?**

Build a `CachedProductService` that wraps a slow repository. The naive version will exhibit the stampede. Fix it so 50 concurrent requests for the same uncached key produce exactly **one** repository call.

## Clarifying Questions

- Single-server or multi-server deployment? (Determines memory vs Redis.)
- Is the cached data per-user or shared? Affects key design and TTL.
- Are stale reads acceptable for a few seconds during a refresh? Affects whether you do "lock during refresh" or "serve stale + refresh in background".
- What happens if Redis is down — fall back to DB, fail fast, or fall back to in-memory?

## Solution

```csharp
public class CachedProductService
{
    private readonly IProductRepository _repo;
    private readonly IMemoryCache _cache;
    private readonly Dictionary<string, SemaphoreSlim> _locks = new();
    private readonly Lock _registry = new();
    private static readonly TimeSpan _ttl = TimeSpan.FromMinutes(5);

    public async Task<Product> GetAsync(int id, CancellationToken ct = default)
    {
        var key = $"product:{id}";
        if (_cache.TryGetValue(key, out Product? cached) && cached is not null) return cached;

        var keyLock = LockFor(key);
        await keyLock.WaitAsync(ct);
        try
        {
            // Double-check: another task may have populated while we waited.
            if (_cache.TryGetValue(key, out cached) && cached is not null) return cached;

            var fresh = await _repo.GetAsync(id, ct);
            _cache.Set(key, fresh, _ttl);
            return fresh;
        }
        finally
        {
            keyLock.Release();
        }
    }

    private SemaphoreSlim LockFor(string key) { lock (_registry) { ... } }
}
```

## Walkthrough

### In-memory cache (`IMemoryCache`)

Lives inside the process. Backed by a `ConcurrentDictionary` with eviction policies.

- **Speed:** ~50-100 ns per read.
- **Capacity:** bounded by process memory.
- **Scope:** *this server only* — server B has its own cache, so a write on A is invisible to B until A's TTL expires and B fetches fresh.
- **Loses everything on restart.**

Right when:
- You run one instance, or each instance can have a different cache (e.g., per-user request optimisation).
- The cached data is cheap to recompute.
- Memory is plentiful.

### Distributed cache (`IDistributedCache` → Redis / NCache / SQL Server)

Lives in a separate service shared by all app instances.

- **Speed:** ~1-5 ms per read (network round-trip).
- **Capacity:** bounded by the cache cluster's memory.
- **Scope:** all servers see the same data — write on A, read on B works.
- **Survives app restart** (Redis itself can persist).

Right when:
- You run multiple instances and need shared state (session storage, rate limiter counters).
- Cached data is expensive (DB query that takes 200 ms).
- You need to invalidate from anywhere.

`IDistributedCache` in .NET serialises values as `byte[]` (no object identity across processes). For complex objects, you typically wrap with `JsonSerializer` or use `Microsoft.Extensions.Caching.StackExchangeRedis`.

```csharp
// Registration
services.AddStackExchangeRedisCache(o => o.Configuration = "localhost:6379");

// Usage
var bytes = await _cache.GetAsync(key, ct);
if (bytes is null) { /* miss → DB → SetAsync */ }
```

### Cache stampede — what happens and how to fix it

Imagine the cache for `product:42` just expired. 50 concurrent requests arrive. Each:

1. Looks up `product:42` — miss.
2. Calls the DB (50 parallel queries for the same row).
3. Writes the result to cache.

The DB takes the hit of 50 simultaneous identical queries. On a high-traffic site, this can knock the DB over when popular keys expire. Worse, it tends to happen *exactly* when traffic is highest because that's when more keys are in flight.

```text
Time →

t=0   request 1 arrives, cache miss, starts DB fetch (50 ms)
t=1ms request 2 arrives, cache miss (still no entry), starts DB fetch
t=2ms request 3, cache miss, starts DB fetch
...
t=50ms all 50 fetches return
       all 50 write the same value to cache (last write wins; harmless)

DB saw 50 identical queries.
```

**Fix: per-key locking with double-check.**

```text
t=0   request 1: cache miss → take lock → cache miss again (good) → DB fetch
t=1ms request 2: cache miss → wait for lock
...
t=50ms request 1: DB returns → cache.Set → release lock
t=50ms request 2: acquires lock → cache HIT now → return cached value
                  (no DB call, even though it had a miss earlier)
```

Only one DB hit, regardless of concurrency. The `SemaphoreSlim` per key serialises the fetch. The double-check inside the locked region handles the case where another task populated the cache between the first check and the lock acquisition.

The kata's `Stampede_protected_cache_collapses_concurrent_misses_to_one_call` test fires 50 concurrent `GetAsync(42)` calls and asserts `repo.CallCount == 1`.

### Other stampede defences

- **Pre-fetch / refresh-ahead:** trigger a background refresh when cache TTL is below a threshold (e.g., 10 % remaining). Reads always serve fresh; refresh happens off the request path.
- **Random TTL jitter:** `_ttl = baseTtl + rand.Next(-30, 30)` seconds — prevents many keys expiring at the same wall-clock instant.
- **Probabilistic early expiration (XFetch):** stochastically refresh some hot keys before they expire. Smooths out load.
- **Stale-while-revalidate:** serve the stale value to the request, schedule a background refresh. Trade slight staleness for zero stampede risk.

### Memory cache concerns at scale

`IMemoryCache` will happily grow until the process runs out of memory. Always set bounds:

```csharp
services.AddMemoryCache(o =>
{
    o.SizeLimit = 10_000;            // entries (size you assign per Set)
    o.CompactionPercentage = 0.25;   // remove 25 % when limit is hit
});

_cache.Set(key, value, new MemoryCacheEntryOptions
{
    Size = 1,                                   // counts toward SizeLimit
    AbsoluteExpirationRelativeToNow = ttl,      // hard expiry
    SlidingExpiration = TimeSpan.FromMinutes(2) // resets on each access
});
```

For Redis, set `--maxmemory` and an eviction policy like `allkeys-lru` so Redis itself sheds entries when full.

## Tradeoffs

- **In-memory** is the fastest and simplest. Use it for read-heavy data with short TTLs on single-instance services or per-instance caches.
- **Distributed** is mandatory for multi-instance state (sessions, idempotency keys, rate limiters). Costs ~1-5 ms per read and adds a deployment dependency.
- **Hybrid (L1 in-memory + L2 Redis)** is common in high-traffic systems: hit L1 first (ns), fall back to L2 (ms), fall back to DB (10s of ms). More complexity to manage invalidation.
- **Stampede protection costs CPU and memory** for the lock registry. For low-traffic apps, the naive cache is fine — measure first.
- **Lock registry can leak** if you create a new `SemaphoreSlim` per unique key forever. For high-cardinality keys, evict locks alongside cache entries.

## Alternatives

1. **`HybridCache`** (.NET 9) — built-in L1 + L2 with stampede protection out of the box. Use this in new code instead of rolling your own.
2. **`LazyCache`** (NuGet) — older library wrapping `IMemoryCache` with `Lazy<T>` for stampede protection.
3. **CDN / edge caching** for HTTP responses — bypasses the app entirely. Right for static-ish content (product pages, public APIs).
4. **Output Caching** (`AddOutputCache` in .NET 7+) — caches the entire HTTP response, not just data. Sits at the middleware layer.

## Follow-up Questions

- The TTL is 5 minutes. A product price changes — how does the cache learn? (Invalidation: explicit `Remove`, or short TTL.)
- How would you implement cache invalidation across servers? (Redis pub/sub, or just rely on TTL + write-through.)
- The `_locks` dictionary grows forever. How do you bound it? (Evict alongside cache entries via `MemoryCacheEntryOptions.PostEvictionCallbacks`.)
- Why does `IDistributedCache.GetAsync` return `byte[]` instead of `T`? (No object identity across processes; serialise to bytes.)
- For 100k req/s on a single hot key, what's the bottleneck after caching? (CPU on serialisation, or network to Redis.)

## Common Mistakes

- Naive cache without stampede protection — works fine in dev (low concurrency), bombs the DB in prod.
- Caching per-user data in a shared key — leaking one user's data to another. Always include user ID in the key.
- Forgetting to set `SizeLimit` — process OOMs after weeks of uptime.
- Using `IMemoryCache` for session data in a multi-server deployment — sessions disappear when load balancer routes the user to a different server.
- Storing JSON-serialised values in `IDistributedCache` without a stable schema — deploys break when types change.
- `cache.Set(key, value)` with no TTL — entries live until eviction, often forever in low-pressure systems.
