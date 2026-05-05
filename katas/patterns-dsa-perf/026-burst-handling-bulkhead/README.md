---
id: patterns-dsa-perf/026-burst-handling-bulkhead
title: "Survive a Black Friday spike — bulkhead, queue, shed-load, autoscale signals"
topic: patterns-dsa-perf
subtopic: scalability
difficulty: senior
companies: []
tags: [bulkhead, backpressure, scalability, shed-load, channel]
estimated_minutes: 25
---

## Problem

Senior/Lead system-design question:

> "Design an Order Processing System for an e-commerce platform that handles massive spikes during Black Friday."

Build a `Bulkhead` that:

- Caps concurrent in-flight requests at N.
- Lets up to M additional requests queue.
- **Sheds load** (fails fast) when both N+M slots are occupied.
- Reports metrics (accepted vs shed) for autoscale signals.

## Clarifying Questions

- Peak rate vs sustained rate? Burst protection is different from steady-state capacity.
- Is "drop the request" acceptable for some endpoints, or must everything be processed eventually?
- What's the downstream's safe concurrency limit (DB connections, external API quotas)?
- Are we sized for 10× normal or 100× normal? Affects the queue depth and autoscale lead time.

## Solution

```csharp
public class Bulkhead
{
    private readonly SemaphoreSlim _gate;
    private readonly Channel<bool> _queue;

    public Bulkhead(int maxConcurrency, int maxQueueDepth)
    {
        _gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        _queue = Channel.CreateBounded<bool>(new BoundedChannelOptions(maxQueueDepth)
        {
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        if (!_queue.Writer.TryWrite(true))
            throw new InvalidOperationException("bulkhead overloaded");   // shed

        try
        {
            await _gate.WaitAsync(ct);
            await _queue.Reader.ReadAsync(ct);
        }
        catch { _queue.Reader.TryRead(out _); throw; }

        try { return await work(ct); }
        finally { _gate.Release(); }
    }
}
```

## Walkthrough

### Three failure modes a Black Friday spike causes

1. **Thread pool exhaustion** — every request takes a thread; under spike the thread pool fills, latencies cascade.
2. **Downstream collapse** — DB connections, third-party APIs hit their own limits and start failing all your requests.
3. **Cascading retries** — clients retry their failed requests, multiplying the load right when you're trying to recover.

The bulkhead pattern addresses #2 directly and helps #1 and #3 indirectly.

### What is a bulkhead

The metaphor is a ship: hulls have **bulkheads** that compartmentalise the interior. If one compartment floods, the others stay watertight; the ship doesn't sink.

In software, a bulkhead **partitions** a resource so failures in one compartment don't sink the whole service:

```text
Without bulkheads:
  All requests → shared thread pool → one slow downstream blocks everything.

With per-downstream bulkheads:
  Order requests → bulkhead A (50 concurrent slots)   → DB
  Email requests → bulkhead B (10 concurrent slots)   → SMTP
  Search requests → bulkhead C (200 concurrent slots) → Elastic
  
  SMTP gets slow → only bulkhead B fills → others unaffected.
```

Each bulkhead caps how much load reaches its downstream. Excess requests either queue (bounded) or fail fast.

### The accept-queue-shed pattern

```text
Request arrives:
  ├─→ Slot available?  ✓ → process immediately
  ├─→ Queue space?     ✓ → wait in queue → process when slot frees
  └─→ Queue full?           → SHED (fail fast with 503)
```

This is **load shedding** — actively rejecting work when you can't keep up. Counterintuitive but critical: by failing fast on the excess, you protect the requests you *can* serve from getting starved.

The kata's `Bulkhead_sheds_load_when_queue_is_full` test demonstrates: 10 requests against a 1-concurrent + 2-queue bulkhead → some accepted, some shed.

### Why fail fast beats infinite queueing

If you queue every excess request, three things happen:

1. **Memory grows.** Each queued request holds its execution context.
2. **Latency explodes.** Requests at the back of the queue see 30+ second waits.
3. **Clients retry.** Most HTTP clients retry on timeout. Your queue grows faster than you drain it.

A bounded queue with shed-load:

- **Caps memory.** N + M outstanding tasks max.
- **Caps latency.** A request that's accepted has bounded wait time.
- **Signals overload to clients.** A 503 with `Retry-After` tells clients to back off.

### Sizing the queue

Rule of thumb:

```
queue_depth ≈ max_concurrency × tolerable_p99_wait / typical_request_duration
```

For 50 concurrent slots, 500ms typical request, willing to wait 2s at p99:

```
queue ≈ 50 × 2000 / 500 = 200
```

Queues much deeper than that hide problems — work piles up faster than it drains, but the system "looks fine" from the inside.

### Bulkhead vs circuit breaker — different jobs

These are often confused:

| | Bulkhead | Circuit Breaker |
|---|---|---|
| **Protects against** | overload (too much traffic) | downstream failures (errors / timeouts) |
| **Detects via** | concurrent slot count | failure rate over a window |
| **Action** | queue or shed new requests | fail fast on subsequent requests for a break period |
| **State** | always counts active work | open / closed / half-open |

Use both together. A bulkhead caps *how many* requests reach a downstream; a circuit breaker stops sending *any* if the downstream is broken. They compose.

```text
Request → Rate Limiter (per IP/user) → Bulkhead (per downstream) → Circuit Breaker (per downstream) → DB
```

### Autoscale signals

For elastic infrastructure, the bulkhead's metrics drive autoscale:

- **`Active` close to `MaxConcurrency`** for sustained periods → scale out (need more instances).
- **`Shed` rate above 0** → already overloaded; emergency scale-out + alert.
- **`Active` near 0** → scale in.

These are leading indicators. By the time CPU is at 90 %, you're already shedding; bulkhead metrics show the pressure earlier.

```csharp
// Pseudo-emit to Prometheus / OpenTelemetry:
metrics.Gauge("bulkhead_active", () => _bulkhead.Active);
metrics.Counter("bulkhead_accepted_total", _bulkhead.Accepted);
metrics.Counter("bulkhead_shed_total", _bulkhead.Shed);
```

### Black Friday readiness checklist

For a Black Friday-style burst:

1. **Bulkheads on every external dependency** — DB, cache, payment gateway, email, search.
2. **Rate limiting at the edge** — Cloudflare / WAF, before the request even reaches your servers.
3. **Circuit breakers** on flaky downstreams.
4. **Cache aggressively** — Redis for read-heavy data; cache product pages, not just data.
5. **Pre-scale** — don't rely on autoscale during the spike; pre-warm 2-3× normal capacity.
6. **Queue async work** — emails, audit logs, analytics → outbox → background workers.
7. **Static "we're busy" page** — when overloaded, serve a static 503 with `Retry-After` instead of failing requests halfway through.
8. **Fail-open vs fail-closed** decisions — payment gateway down? Block orders (fail-closed). Recommendation engine down? Show defaults (fail-open).

### Operational mindset

The system in normal operation runs at maybe 10 % of peak. Black Friday is 10×. You can't predict exactly which endpoint hits the cap first; you instrument **all** of them.

The bulkhead doesn't increase capacity. It **clarifies** when you're at capacity, so the system degrades predictably instead of catastrophically.

### .NET specifics

- `SemaphoreSlim` for the slot counter — async-friendly, fast.
- `Channel<T>` for the queue — bounded, supports `DropWrite` / `DropNewest` / `DropOldest` policies.
- `Polly`'s `BulkheadStrategy` (v8+) provides this pattern packaged with retry/circuit-breaker integration.
- `Microsoft.AspNetCore.RateLimiting` (`AddConcurrencyLimiter`) is a built-in bulkhead at the request layer.

For new code, prefer the BCL's built-ins or Polly. The kata builds it from primitives to show what's underneath.

## Tradeoffs

- **Bulkhead per resource**, not per service — different downstreams have different limits.
- **Queue depth tuning is critical** — too shallow drops legitimate traffic; too deep hides problems.
- **Shed loudly** — clients need to know they were shed (503 with Retry-After), not just timeout.
- **Combine with circuit breakers** for full resilience.
- **Pair with rate limiting at the edge** — the cheaper place to reject is upstream of your servers.

## Alternatives

1. **`Polly.Bulkhead`** — same pattern, packaged. Use this in production.
2. **`AddConcurrencyLimiter`** in `Microsoft.AspNetCore.RateLimiting` — request-level bulkhead built into ASP.NET Core.
3. **Token bucket / leaky bucket rate limiter** — fixes the *rate* of work; bulkhead fixes the *concurrency*. Different tools.
4. **Bulkhead at the queue layer** — upstream queue depth caps load; rare in HTTP-driven systems.

## Follow-up Questions

- A request was accepted into the queue but hasn't reached a slot yet. The client cancels. What happens to the queued slot?
- The bulkhead's queue depth is 100. After Black Friday, it's still set to 100 in normal load. Is that a problem?
- For 50 concurrent DB connections, what's the right `MaxConcurrency`?
- Why doesn't Polly's circuit breaker also do bulkhead-style queueing?
- A health check endpoint goes through the bulkhead. The bulkhead is overloaded → health check fails → load balancer pulls the instance → less capacity. What's the fix? (Health checks bypass bulkheads.)

## Common Mistakes

- **Unbounded queue** — under spike, memory blows up; latency explodes; clients retry → worse.
- **One bulkhead for everything** — slow email blocks orders.
- **No metrics** — you don't know you're shedding until users complain.
- **Bulkhead but no circuit breaker** — overload the downstream, but keep trying instead of backing off.
- **Bulkhead at the wrong level** — at the controller (too coarse) or per-method (too fine).
- **Setting `MaxConcurrency` higher than the downstream's actual capacity** — the bulkhead doesn't help; you've just moved the bottleneck.
