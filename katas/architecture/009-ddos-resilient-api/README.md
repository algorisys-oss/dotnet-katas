---
id: architecture/009-ddos-resilient-api
title: "Architect a DDoS-resilient API: layered defenses, token bucket, progressive penalties"
topic: architecture
subtopic: security
difficulty: senior
companies: []
tags: [ddos, rate-limit, token-bucket, defense-in-depth, security]
estimated_minutes: 25
---

## Problem

Architect-level question:

> "How do you architect a system to withstand massive DDoS attacks while remaining functional for legitimate users?"

Build the **application-layer slice** of DDoS defense: per-client token bucket rate limit + progressive penalties (temporary bans escalating with repeat violations). Combine into a single `DdosGate.Check(clientKey, now)` decision.

Then explain why **application-layer defense is the last layer** in a real DDoS strategy, not the first.

## Clarifying Questions

- Volumetric attack (bandwidth saturation) or application-layer (Layer 7)? Defenses differ wildly.
- Is the API public-internet, B2B (known IPs), or internal?
- What's "legitimate": authenticated only, or anonymous reads allowed?
- Do you have CDN / WAF / cloud DDoS protection in front? Mostly determines what the app even sees.
- Geographic routing requirements?

## Solution

```csharp
public class TokenBucketRateLimiter
{
    public bool TryConsume(string key, DateTimeOffset now)
    {
        // Refill: tokens += elapsed * refillRate, capped at capacity.
        // Consume: if tokens >= 1, decrement and return true; else false.
    }
}

public class PenaltyTracker
{
    // Repeat offenders get escalating bans: 1s → 5s → 30s → 5min.
    public TimeSpan RegisterViolation(string key, DateTimeOffset now);
    public bool IsBanned(string key, DateTimeOffset now);
}

public class DdosGate
{
    public ClientDecision Check(string clientKey, DateTimeOffset now)
    {
        if (_penalty.IsBanned(clientKey, now)) return new(false, "banned");
        if (_bucket.TryConsume(clientKey, now)) return new(true);
        var ban = _penalty.RegisterViolation(clientKey, now);
        return new(false, "rate-limited", ban);
    }
}
```

## Walkthrough

### What "DDoS resilient" actually means

DDoS is a class of attacks designed to overwhelm a service:

- **Volumetric (Layer 3/4)**: flood the network; SYN flood, UDP amplification, TCP reset attacks. Measured in Gbps.
- **Application (Layer 7)**: target expensive endpoints with many small valid-looking requests; login attempts, search queries, password resets.

No application code can defend against a 100 Gbps volumetric flood: the packets don't reach your servers in any usable form. That's a network-layer problem.

What application code **can** do:

- **Rate limit per identity** so a single IP / user can't overwhelm specific endpoints.
- **Identify abusive patterns** (a thousand failed logins from one IP) and lock them out.
- **Shed expensive operations** before they consume real resources.
- **Fast-fail** so the cost of rejecting bad traffic stays low.

The application layer is the **inner ring** of defense. The outer rings (CDN, WAF, BGP scrubbing) handle volume; the inner layer handles cleverness.

### The defense-in-depth stack

```text
[ Internet ]
     ↓
[ DNS / Anycast ]                    ← geographic distribution; no single edge to flood
     ↓
[ DDoS scrubbing service ]           ← Cloudflare, Akamai, AWS Shield. Filters volumetric.
[ CDN ]                              ← serves cached responses without hitting origin.
     ↓
[ WAF: rule-based filters ]         ← blocks known patterns (SQLi, XSS, Tor exits).
[ Edge rate limiter ]                ← per-IP global limits at the edge. Cheap.
     ↓
[ Load balancer ]
     ↓
[ Application servers ]
   ├─ Token bucket per IP / user     ← THIS KATA
   ├─ Token bucket per endpoint
   ├─ Bulkhead per downstream
   ├─ Circuit breaker
   └─ Slow path handlers
     ↓
[ Origin DB / cache ]
```

Each layer drops some fraction of bad traffic. By the time it reaches your code, only a small fraction remains, but it's the cleverest 1 % that learned to evade the outer rings.

### Token bucket: the standard rate-limit algorithm

A bucket holds up to `N` tokens. It refills at rate `R` tokens per second. Each request consumes one token:

```text
Bucket capacity: 10 tokens
Refill rate: 2 tokens/second

Time 0:  bucket [10/10]  ← full
Time 0:  request 1 → consume → [9/10]
Time 0:  request 2-10 (instant burst) → [0/10]
Time 0:  request 11 → REJECTED (no tokens)
Time 0.5s: 1 token refilled → [1/10]
Time 0.5s: request 12 → accepted → [0/10]
```

The properties:

- **Allows bursts** up to `N` requests instantly. Good for legitimate UX (page load fires 5 API calls; all should pass).
- **Sustained rate is `R`** requests/second. Caps abuse over time.
- **Per-client buckets.** Each IP / user has its own. One client's heavy use doesn't starve others.

Tuning rule of thumb:

- Burst (`N`) ≈ "what a legitimate user might do in a 5-second window".
- Sustained (`R`) ≈ "what a legitimate user does over time, averaged".

### Why progressive penalties

A single rate-limit rejection is a soft signal: "you just hit the limit". A *repeated* rejection is hostile traffic: "you've been hitting the limit for 30 seconds".

Escalating bans:

```text
1st violation → 1 second ban.   "Slow down."
2nd violation → 5 second ban.    "We're watching."
3rd violation → 30 second ban.   "Stop trying."
4th+ violation → 5 minute ban.   "Definitely an attack."
```

This penalises persistence. Legitimate clients who hit a limit once and back off recover quickly. Attackers who keep trying find their own ban times growing exponentially: eventually they give up or get more obvious.

The kata's `Penalty_escalates_with_repeat_violations` test demonstrates the escalation. `DdosGate_combines_rate_limit_and_penalty` shows the integration.

### Per-IP isn't enough: partition by identity

Per-IP rate limiting protects against one attacker behind one IP. Real attackers use:

- **Botnets.** Thousands of IPs each making "normal" rates.
- **NAT / corporate proxies.** Many legitimate users share an IP. Per-IP limits punish them.
- **Cloud IP rotation.** Attackers cycle through IPs every few seconds.

So multi-axis identity is the right model:

- **Authenticated user id** (when available).
- **API key** (B2B).
- **IP + user-agent fingerprint** (anonymous).
- **TLS client certificate** (mTLS).

For login endpoints, **per-username** rate limiting prevents credential stuffing: one IP trying 1000 different usernames hits the per-username limit, not the per-IP limit.

### What the application layer should NOT try to do

- **Block ranges of IPs** at the app layer: too slow; do it at the WAF or firewall.
- **Pattern-match request bodies** for SQL injection: that's WAF territory.
- **Identify Tor exits** by IP: let a service like the Tor Project's exit-list integrate at the edge.
- **Solve CAPTCHAs at the application.** Use Cloudflare Turnstile / hCaptcha at the edge.

The application's job is **fast, cheap, identity-aware filtering**. Anything CPU-heavy belongs at the edge.

### Storage for rate limit state

The kata uses an in-process `Dictionary`. Production options:

- **In-process.** Fastest; doesn't share across instances. OK if your load balancer has sticky sessions.
- **Redis.** Shared state; per-IP counters work across all instances. Adds 1-2 ms per request.
- **Edge service (Cloudflare, etc.)**: limits applied before reaching your servers.

For high-rate APIs, Redis is the standard. The atomic `INCR` + `EXPIRE` operations are cheap and the algorithm is identical.

### The "remain functional for legitimate users" constraint

A naive rate limiter applied uniformly during an attack will reject many legitimate users: the limit was tuned for normal load, but normal+attack pushes everyone over.

Mitigations:

- **Pre-existing customers get higher limits.** API key with reputation > anonymous IP.
- **Easy paths cached aggressively at edge.** Product pages should be 100 % CDN; the API is hit only for write operations.
- **Static fallback.** When the API is overloaded, serve a static "degraded mode" page from CDN.
- **Queue-and-retry for non-critical endpoints.** Analytics events go to a queue; processing can lag during attack.

The goal isn't to "stop the attack" entirely; it's to keep legitimate traffic flowing while you (or your CDN) deal with the volume.

### Logging and signals

Every rate-limit decision should emit a metric:

- `rate_limit_rejections_total{key, reason}` counter.
- `bans_active_total{tier}` gauge.
- `tracked_clients_total` gauge.

A sudden spike in rejections is your DDoS alarm. Your SOC team can correlate with traffic-volume metrics and decide whether to escalate to manual mitigation (firewall rules, CDN tuning, regional blocks).

### What "regional blocks" looks like

In a sustained attack, geo-blocking is a sledgehammer:

- Block traffic from regions where you have no legitimate users.
- Enable a CAPTCHA challenge for regions with mixed legitimate/attack traffic.
- Whitelist known-good IP ranges (corporate users, payment processors).

These decisions live at the WAF / CDN layer, not the application. Your app emits metrics; ops decides.

### Standard tools for the application layer in .NET

- **`Microsoft.AspNetCore.RateLimiting`** (.NET 7+): token bucket, fixed window, sliding window, concurrency limiter. Built in.
- **Polly's `RateLimit`**: for outgoing rate limits (calling third-party APIs).
- **`AspNetCoreRateLimit`** (NuGet): older but still maintained.

The kata builds it from primitives to show what's underneath. Use the BCL one in production.

## Tradeoffs

This code is the last ring, not the first, and that framing decides everything else. No application-layer limiter survives a 100 Gbps volumetric flood, because the packets never arrive in a form your process can reject. Anycast, scrubbing, CDN, and WAF handle volume. What reaches `DdosGate.Check` is the fraction of traffic clever enough to look legitimate, and rejecting it has to cost less than serving it.

Token bucket over fixed window is as much a UX decision as a defensive one. A bucket of 10 refilling at 2 per second lets a page load fire five API calls at once while still capping the sustained rate at 2/s. A fixed window with the same average rejects that burst, and it has a boundary problem of its own: a client can spend a full quota at the end of one window and again at the start of the next, briefly doubling the intended rate.

Per-IP is an identity axis that fails in both directions. A botnet hands the attacker thousands of IPs each behaving normally, so per-IP limits never trigger. A corporate NAT puts hundreds of legitimate users behind one address, so per-IP limits punish them. Authenticated user id, API key, and a per-username limit on login endpoints all measure something an attacker cannot rotate cheaply. Credential stuffing is stopped by the per-username limit, not the per-IP one.

Progressive penalties trade a small false-positive risk for a large cut in sustained load. A legitimate client that trips the limit once and backs off pays a one-second ban and never notices. One that keeps hammering climbs to five minutes, so the attacker's cost rises while your cost per rejection stays flat. The risk is a buggy retry loop in a paying customer's integration escalating itself into a five-minute outage, which is the argument for exempting authenticated keys with reputation.

Where the counters live is a real cost, not a detail. In-process dictionaries are free and per-instance, so an attacker spread across ten instances gets ten times the intended budget. Redis makes the limit global and adds 1-2 ms to every request, attack traffic or not. Sticky sessions make in-process defensible; anything else at scale wants Redis, and the highest-volume limits want to sit at the edge where they cost you nothing.

## Alternatives

1. **Cloudflare / Akamai / AWS Shield.** Managed DDoS at the edge. Massive scale; some app-layer rules included.
2. **`AspNetCoreRateLimit`**: feature-rich; supports per-endpoint and per-claim policies.
3. **Service Mesh sidecars** (Istio, Linkerd): rate limit at the network layer between services.
4. **Database-level limits.** `MAX_USER_CONNECTIONS` in MySQL, throttle plans in SQL Server. Last-ditch protection.

## Follow-up Questions

- An attacker rotates 10,000 IPs at 1 RPS each. Does per-IP rate limiting help?
- Why is per-username rate limiting essential for login endpoints?
- A CDN absorbs 99 % of the traffic. The 1 % that reaches your origin is still 100k req/s. What does your token bucket budget look like?
- The penalty's strike counter never decays. Is that right? When would you reset?
- For a B2B API with 5000 customers, is per-API-key rate limiting enough?

## Common Mistakes

- **App-layer-only defense.** Gets overwhelmed at the network layer first.
- **Per-IP limits for login.** Credential stuffing across many usernames evades.
- **Fixed-window rate limits.** Burst at the boundary doubles effective rate.
- **No metrics on rejections.** DDoS arrives unnoticed.
- **No progressive penalties.** Attackers retry forever at low rate.
- **Same limits for authenticated and anonymous.** Paying customers get punished alongside attackers.
