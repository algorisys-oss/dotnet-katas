---
id: web-api/020-health-checks
title: "Health checks: readiness vs liveness, and what each one signals"
topic: web-api
subtopic: operations
difficulty: mid
companies: []
tags: [health-checks, readiness, liveness, kubernetes, operations]
estimated_minutes: 18
---

## Problem

Mid interview question:

> "Explain health checks and the difference between readiness and liveness."

Build an API with:

1. **Liveness** at `/health/live`: "is the process alive at all?". Cheap, no dependencies. **Failure → restart**.
2. **Readiness** at `/health/ready`: "should this instance receive traffic?". Includes DB and downstream API probes. **Failure → stop sending traffic, but DON'T restart**.
3. A combined `/health` for diagnostics.

Then explain the operational decisions: should a DB outage fail liveness?

## Clarifying Questions

- What's the orchestrator: Kubernetes, Azure App Service, AWS ECS? The probe semantics are similar but configured differently.
- Does the app have meaningful in-process state that's expensive to rebuild? Affects whether restart is acceptable.
- Are dependencies critical (can't serve any traffic without them) or optional (degraded mode is acceptable)?
- Is this a public-facing service or internal? Affects how aggressive the readiness probe should be.

## Solution

```csharp
builder.Services.AddHealthChecks()
    .AddCheck("liveness", () => HealthCheckResult.Healthy("alive"), tags: new[] { "live" })
    .AddCheck<DatabaseHealthCheck>("database", tags: new[] { "ready" })
    .AddCheck<DownstreamHealthCheck>("downstream", tags: new[] { "ready" });

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapHealthChecks("/health");   // combined: all checks
```

## Walkthrough

### The two questions an orchestrator asks

```text
Liveness:   "Is the process responding at all?"
            If NO → kill the container and start a new one.

Readiness:  "Is this instance ready to serve traffic right now?"
            If NO → take it out of the load-balancer rotation, but leave it running.
            If YES → restore traffic (no restart needed).
```

Most orchestrators (Kubernetes, App Service, ECS) ping these at intervals. The endpoints' job is to give the right answer cheaply and quickly.

### Why they're separate

A naive single endpoint that fails when "anything is wrong" causes:

- **DB outage** → liveness fails → container restart → cold cache, dropped connections, more pressure on the recovering DB. Cascading collapse.
- **Slow start** → liveness fails for the first 30s → orchestrator kills the freshly-started container before it warms up. Restart loop.

Splitting:

- Liveness is "process alive". Restart only when truly dead: uncaught exception loop, stuck thread pool.
- Readiness is "ready to serve". Pull from rotation when dependencies are unreachable; restore when they recover. **No restart needed**.

The kata's `Liveness_responds_healthy_even_when_dependencies_fail` test makes this explicit: even when DB and downstream are both broken, liveness stays healthy because the **process** is fine.

### What goes where

**Liveness check should NOT include**:

- Database connectivity
- External API health
- Cache health
- Anything that can fail transiently

**Liveness should include**:

- Process is responding to HTTP at all (the implicit check in just running).
- A simple in-memory check that proves the request pipeline works.
- Maybe a deadlock canary (last successful timestamp).

**Readiness should include**:

- Database connectivity (if the app needs it for any request).
- Critical downstream APIs.
- Cache (if the app degrades catastrophically without it).
- Application-specific state (warm-up complete, config loaded).

### `Healthy / Degraded / Unhealthy`

Three states, two protocol mappings:

```text
Healthy   → HTTP 200, body "Healthy"
Degraded  → HTTP 200, body "Degraded"   ← still serving, but reduced
Unhealthy → HTTP 503, body "Unhealthy"  ← stop sending traffic
```

**Degraded** is a powerful state. The kata's `Readiness_returns_200_Degraded_when_only_downstream_is_slow` test demonstrates: downstream is slow but the app can still serve some requests. Returning Degraded keeps traffic flowing while signalling impairment to monitoring.

A typical use: "core endpoint works (DB up); recommendations endpoint returns defaults (recommendation API down)" → readiness Degraded.

By default, the endpoint maps:
- Healthy + Degraded → 200
- Unhealthy → 503

Override via `HealthCheckOptions.ResultStatusCodes` if you want different mapping (e.g., return 200 even when unhealthy, useful for shallow load-balancer probes).

### The "should DB outage fail liveness" trap

The intuitive answer: yes, of course; if I can't talk to the DB, I'm broken.

The right answer: **no**.

Reasoning: if DB is down for 30 seconds, you don't want every instance restarting. Restarted containers have:

- Cold cache.
- Cold connection pool (more connections needed during recovery).
- Lost in-flight work.
- Potential thundering herd on dependent services.

What you DO want:

- Readiness fails → load balancer stops sending traffic.
- DB recovers → readiness passes → traffic returns naturally.
- No restart, no thundering herd.

A DB outage is a readiness concern, not a liveness concern. **Liveness fails should be process bugs**: deadlock, unrecoverable exception loop, thread pool exhaustion.

### Probe configuration in Kubernetes

```yaml
livenessProbe:
  httpGet: { path: /health/live, port: 8080 }
  initialDelaySeconds: 30
  periodSeconds: 10
  failureThreshold: 3        # fails 3× then restart

readinessProbe:
  httpGet: { path: /health/ready, port: 8080 }
  initialDelaySeconds: 5
  periodSeconds: 5
  failureThreshold: 1        # fails once → out of rotation
```

Tuning:

- **`initialDelaySeconds`**: give the app time to start. For .NET apps with heavy DI, 30s is reasonable.
- **`periodSeconds`**: how often to probe. 10s for liveness, 5s for readiness is common.
- **`failureThreshold`**: how many failures before action. Liveness: tolerate 3 (avoid flapping); readiness: 1 (act fast).

Wrong values cause restart storms or slow recovery. Read your platform's docs.

### Azure App Service / Container Apps

App Service has its own health-check feature: set the path to `/health/ready` (it doesn't distinguish liveness vs readiness; treats failure as restart-worthy).

Container Apps and AKS support both probes properly.

### Authoring `IHealthCheck`

```csharp
public class DatabaseHealthCheck : IHealthCheck
{
    private readonly MyDbContext _db;
    public DatabaseHealthCheck(MyDbContext db) => _db = db;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext ctx, CancellationToken ct = default)
    {
        try
        {
            await _db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
            return HealthCheckResult.Healthy("DB reachable");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("DB unreachable", ex);
        }
    }
}
```

Or use the official packages:

- `AspNetCore.HealthChecks.SqlServer`: `SELECT 1` against SQL Server.
- `AspNetCore.HealthChecks.Redis`: Redis PING.
- `AspNetCore.HealthChecks.AzureServiceBus`: Service Bus connectivity.

These give canonical implementations without custom code.

### Probes shouldn't be expensive

Each probe runs every 5-10 seconds per instance. For 100 instances:

- 10 readiness checks/sec.
- Each hits the DB.
- 10 extra DB queries/sec just for health.

Multiply by every team and the DB has substantial overhead from health checks alone.

Options:

- **Cache the DB probe result** for ~5 seconds. Stale-but-good.
- **Use a cheap query** (`SELECT 1` not `SELECT count(*) FROM big_table`).
- **Don't health-check the DB at all** if the app fails fast on real DB requests anyway. A failing query naturally signals upstream.

### What `HealthCheckOptions.ResponseWriter` does

By default, the response is a single word: `Healthy`, `Degraded`, or `Unhealthy`. For monitoring tools that need details:

```csharp
app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = async (ctx, report) =>
    {
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            entries = report.Entries.Select(e => new { name = e.Key, status = e.Value.Status.ToString(), description = e.Value.Description })
        }));
    }
});
```

Returns each individual check's status: useful for dashboards (Prometheus, Datadog) that scrape the JSON.

### Authentication on health endpoints

For internal-only health endpoints exposed only on the cluster network: no auth.
For public-facing health endpoints: gate with auth, or expose a separate restricted endpoint at `/admin/health` for ops.

Don't leak dependency status (DB host, version, etc.) to anonymous callers: it's reconnaissance for attackers. The default response shape (`Healthy`/`Unhealthy` only) is fine; the JSON ResponseWriter version should be auth-gated.

### Pre-built health-check packages

- `AspNetCore.HealthChecks.UI`: a web dashboard that polls multiple health endpoints. Useful for ops portals.
- `AspNetCore.HealthChecks.Publisher.Prometheus`: emit health as Prometheus metrics for alerting.

## Tradeoffs

The whole design rests on one asymmetry: a failed liveness probe restarts the container, while a failed readiness probe only pulls it from rotation. Restart is destructive and readiness is reversible. That asymmetry sets the thresholds too. Liveness tolerates three consecutive failures because restarts are expensive and flapping is worse; readiness acts on the first failure because dropping one instance costs almost nothing.

It is also why a database outage must not fail liveness, however wrong that feels. Fail liveness on a 30-second DB blip and every instance restarts at once, each returning with a cold cache and an empty connection pool, all reconnecting to the database that was already struggling. Fail readiness instead and the instances stay up, stop taking traffic, and rejoin rotation the moment the probe passes. Liveness is for faults the process cannot recover from on its own: deadlock, an unrecoverable exception loop, thread-pool exhaustion.

Degraded is the state most teams skip, and it is the one that keeps you serving. Healthy and Degraded both map to 200, so a Degraded readiness result holds the instance in rotation while telling monitoring that something is impaired. Use it when the core path works and a secondary one does not: the DB is up so orders serve, the recommendation API is down so that endpoint returns defaults. Reserve Unhealthy and its 503 for when no useful request can be served at all.

Probes are cheap per call and expensive in aggregate. A ten-second readiness period across 100 instances is 10 database round-trips a second before a single user request arrives. Pick one of: `SELECT 1` instead of a real query, a probe result cached for a few seconds, or no DB probe at all when a failing request would surface the outage anyway.

The detailed JSON `ResponseWriter` is a separate decision from the probe itself. Dashboards want per-check names and descriptions; an anonymous caller getting the same body learns your dependency topology for free. Keep the plain one-word response on the public path and auth-gate the detailed one.

## Alternatives

1. **`AspNetCore.HealthChecks.*` packages**: pre-built probes.
2. **`HealthChecks.UI`**: a dashboard for many health endpoints.
3. **Custom monitoring agent.** Pull-based via Prometheus exporter, push-based via OpenTelemetry.
4. **Synthetic transactions.** External monitoring that exercises real endpoints, not just a static health check.

## Follow-up Questions

- A DB query times out at the readiness probe but works in the application. What might explain it? (Connection pool exhausted by other readiness probes.)
- Liveness fails 3 times in a row → restart. The restart takes 30 seconds. During that 30 seconds, what does the load balancer do? (Routes around it.)
- Why is `Degraded` a useful state? When have you used it?
- A microservice has 5 dependencies. Should readiness fail if any one is down? (Depends on whether the service can degrade gracefully without it.)
- For a stateless service that re-creates state on startup, why is restart cheap? (No warm-up cost; cache rebuilds quickly.)

## Common Mistakes

- **Liveness includes DB check.** DB outage triggers restart storm.
- **Readiness too lenient.** Instances accept traffic before they're warm.
- **Expensive health-check queries.** Probes pile up and add load to the DB.
- **No `initialDelaySeconds`**: orchestrator kills new instances before they finish starting.
- **Single endpoint for both probes.** Orchestrator can't distinguish "restart me" from "remove me".
- **Public health endpoint reveals dependencies and versions.** Info leakage.
