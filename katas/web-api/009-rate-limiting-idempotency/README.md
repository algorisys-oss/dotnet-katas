---
id: web-api/009-rate-limiting-idempotency
title: "Build rate-limiting middleware and idempotency keys for POST endpoints"
topic: web-api
subtopic: reliability
difficulty: senior
companies: []
tags: [rate-limiting, idempotency, middleware, retry-after]
estimated_minutes: 30
---

## Problem

Two Mid/Senior interview questions in one kata:

1. **Design a rate-limiting middleware for an ASP.NET Core API.**
2. **How do you ensure idempotency in a POST or PUT API endpoint?**

Build:

- A rate limiter that allows N requests per window per partition (IP-based here), returns 429 with `Retry-After` when exceeded.
- An idempotency middleware that reads an `Idempotency-Key` header and replays the cached response on duplicate requests.

## Clarifying Questions

- **Rate limit**: per-IP, per-user, per-endpoint, or global? (Each is a different partition strategy.)
- **Algorithm**: fixed window, sliding window, token bucket, leaky bucket? (Different responsiveness/burst trade-offs.)
- **Idempotency scope**: per-user or global? Affects key collisions.
- **Idempotency TTL**: 24 hours, 7 days, forever? (Replays after expiry hit the DB twice.)
- **What happens if the original request was 4xx/5xx — do we replay the failure or retry?** (Standard: replay only success, 2xx responses.)

## Solution

### Rate limiter (built-in `Microsoft.AspNetCore.RateLimiting`, .NET 7+)

```csharp
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 3,
                Window = TimeSpan.FromSeconds(1),
                QueueLimit = 0
            }));

    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        ctx.HttpContext.Response.Headers["Retry-After"] = "1";
        await ctx.HttpContext.Response.WriteAsync("rate limit exceeded", ct);
    };
});
app.UseRateLimiter();
```

### Idempotency middleware

```csharp
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Method != "POST" && ctx.Request.Method != "PUT") { await next(); return; }
    if (!ctx.Request.Headers.TryGetValue("Idempotency-Key", out var key)) { await next(); return; }

    var store = ctx.RequestServices.GetRequiredService<IIdempotencyStore>();
    var existing = await store.TryGetAsync(key.ToString(), ctx.RequestAborted);
    if (existing.Found)
    {
        ctx.Response.StatusCode = 200;
        ctx.Response.Headers["X-Idempotent-Replay"] = "true";
        await ctx.Response.WriteAsync(existing.CachedResponse ?? "");
        return;
    }

    // Capture downstream response, store it, replay on subsequent requests.
    var originalBody = ctx.Response.Body;
    using var capture = new MemoryStream();
    ctx.Response.Body = capture;
    await next();
    capture.Position = 0;
    var body = await new StreamReader(capture).ReadToEndAsync();
    if (ctx.Response.StatusCode is >= 200 and < 300)
        await store.SetAsync(key.ToString(), body, ctx.RequestAborted);
    capture.Position = 0;
    await capture.CopyToAsync(originalBody);
});
```

## Walkthrough

### Rate limiting algorithms — pick one

| Algorithm | How | Pro | Con |
|---|---|---|---|
| **Fixed window** | N requests per wall-clock window (e.g., 100/sec at sec boundaries) | simplest | bursts at window boundaries |
| **Sliding window** | N requests in any rolling N-second window | smoother | more state per partition |
| **Token bucket** | Tokens refill at rate R; each request takes one | allows bursts up to bucket size | tunable but more knobs |
| **Leaky bucket** | Fixed-rate drain; queue holds excess | smooths output rate | adds latency |

The kata uses **fixed window** because it's the simplest and `AddFixedWindowLimiter` is built in. For most public APIs, fixed window with a 1-second window is good enough.

### Why "per partition"

Without partitioning, one IP can exhaust the global limit and starve everyone. Partition by:

- **IP address** (anonymous APIs).
- **User ID** (authenticated APIs).
- **API key** (B2B).
- **Endpoint + IP** (different limits per endpoint).

`PartitionedRateLimiter.Create<HttpContext, TKey>` lets the partition key be anything — the kata uses IP. In production, fall back to user ID when authenticated, IP otherwise.

### `Retry-After` header is mandatory

When you return 429, include `Retry-After: <seconds>`. Well-behaved clients (most HTTP libraries, CDN edge nodes) parse it and back off accordingly. Without it, clients may retry immediately and just hit the rate limit again — wasting both ends.

The header can be a number of seconds *or* an HTTP-date. Seconds is simpler.

### Distributed rate limiting

In-process limiter works for single-instance services. For horizontal scaling:

- **Sticky sessions** — route the same client to the same instance. Hack; defeats load balancing.
- **Redis-backed counters** — `INCR` + `EXPIRE` per partition. Each instance reads a shared counter. Adds 1-2 ms per request.
- **Layer-7 load balancer** — many cloud LBs (Cloudflare, AWS WAF, Azure Front Door) do rate limiting at the edge. Often the right choice for public APIs — cheaper and faster.

The .NET built-in is in-process. For multi-instance: combine with edge limiting, or use a Redis-backed library.

### Why idempotency matters for POST

GET and DELETE are naturally idempotent — calling twice has the same effect as calling once. POST is the dangerous one: "create order" called twice creates two orders. With network retries (mobile flaky connections, gateway timeouts, client crashes), the same request can be retried without the client knowing whether the first attempt succeeded.

The Idempotency-Key pattern (popularised by Stripe):

```text
Client generates a UUID:                         Idempotency-Key: 9f2a4b...

First call:                                      Server processes; stores (key → response).
Network drops; client retries with same key:     Server sees duplicate; replays cached response.

Result: client sees one order, even after a network retry.
```

### Implementation detail — capture the response body

The middleware must *capture* the response written by downstream handlers, store it under the key, and then re-emit it on the wire. The stream juggling looks awkward but is necessary:

```text
1. Replace Response.Body with a MemoryStream.
2. Call next() — handler writes to the MemoryStream.
3. Read MemoryStream → store under the key.
4. Restore the original Response.Body and copy MemoryStream → it.
```

If you skipped step 3, you'd have nothing to replay. If you skipped step 4, the client would get an empty response.

### Idempotency rules

- **Apply only to mutation methods** (POST, PUT, PATCH, DELETE). GET should be idempotent already.
- **Cache only successful responses** (2xx). Don't cache 4xx/5xx — let the client retry on transient failures.
- **Set a TTL** on the cache (24 hours typical). Long enough to outlast retries; short enough to bound memory.
- **Scope by user** in case keys collide across users — common pattern: `{userId}:{idempotencyKey}`.
- **Validate the request body matches** if you're paranoid — same key with different body should be a 422 (unprocessable). Stripe does this.

### Production storage — Redis with TTL

```csharp
public class RedisIdempotencyStore : IIdempotencyStore
{
    public async Task SetAsync(string key, string response, CancellationToken ct) =>
        await _redis.StringSetAsync($"idem:{key}", response, expiry: TimeSpan.FromHours(24));
}
```

Redis is the natural fit — fast, atomic SET-with-EXPIRE, distributed. The kata uses an in-memory `ConcurrentDictionary` for testability.

### Race condition: two concurrent requests with the same key

The naive flow has a race:

```text
Time → 
T1: read key → not found → process → write
T2:   read key → not found (T1 hasn't written yet) → process → write
```

Both end up creating duplicates. Fixes:

- **Distributed lock per key** (Redis SET NX / `SemaphoreSlim` per key in single-instance).
- **Atomic "claim" then process** — `INSERT ... ON CONFLICT DO NOTHING`; loser sees existing row.
- **Database unique constraint** on the idempotency key — duplicate insert throws; treat as "already processed".

Production implementations use one of these. The kata's in-memory store is "claim by writing", which is racy by design but simple — acceptable for the scope.

## Tradeoffs

- **Built-in `RateLimiter`** is fine for in-process / single instance. For multi-instance, supplement with edge limiting or Redis.
- **Fixed window** is simple but burst-prone at boundaries. Sliding window costs more memory.
- **Idempotency adds latency** — every POST does a cache lookup. Negligible vs DB write.
- **Idempotency assumes the client cooperates** — generates and reuses a stable key on retry. If clients always generate fresh keys, the protection is gone.
- **TTL bounds the protection** — if the cache expires and the client retries, you get a duplicate. Pick TTL based on retry policies.

## Alternatives

1. **Polly's RateLimit policies** — same idea, different API. Useful when applying rate limiting to outgoing HTTP calls (egress) instead of incoming.
2. **Cloudflare / AWS WAF / Azure Front Door** — rate limit at the edge; far cheaper than per-request app code.
3. **Database-level idempotency** — a UNIQUE constraint on `(idempotency_key, user_id)`. INSERT-ON-DUPLICATE handles concurrency naturally.
4. **Outbox pattern** — for the case where idempotency must extend to side effects (email sent, payment charged), persist the work as an event and dedupe on processing.

## Follow-up Questions

- A request times out before the response reaches the client. What does the client do, and what should the server have done?
- Why is GET naturally idempotent? Are there exceptions? (PATCH-like semantics on read-trackers.)
- The cache stores successful responses. What about partial successes (200 with a "warning" body)? Cache or not?
- How does Stripe handle the case where the same idempotency key has different request bodies? (HTTP 422 — Unprocessable.)
- Implement a sliding-window rate limiter from scratch. Where does the state live?

## Common Mistakes

- Returning 429 without `Retry-After` — clients retry immediately, hammering you.
- Caching error responses as idempotent — client never gets the chance to fix and retry.
- Per-IP rate limiting without per-user fallback — many users behind a corporate NAT share an IP.
- Idempotency-Key without a TTL — cache grows unbounded.
- Race on first-write — two concurrent requests both create new records when one should replay the other's.
- Trusting the client to generate unique keys — sometimes they don't (bug, fixed UUID). Add server-side dedup checks.
