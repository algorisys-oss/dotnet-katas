---
id: architecture/011-serverless-coldstart
title: "Serverless cold start: what it is, why it hurts, and how to mitigate it"
topic: architecture
subtopic: serverless
difficulty: senior
companies: []
tags: [serverless, azure-functions, lambda, cold-start, aot]
estimated_minutes: 22
---

## Problem

Architect-level question:

> "Explain Serverless architecture (e.g., Azure Functions / AWS Lambda). What are its limitations and cold-start problems?"

Build a `StatelessFunction` that demonstrates the **idempotent init pattern**: cold start initialises once per process; warm invocations skip it. Then explain the levers for reducing cold-start time and when to reach for which.

## Clarifying Questions

- Which platform: Azure Functions Consumption / Premium / Container, AWS Lambda, GCP Cloud Functions? Mitigations differ.
- Is the function user-facing (latency-sensitive) or background (cold start hidden)?
- What's the runtime: .NET in-process, isolated, container? Affects cold-start magnitude.
- Are you locked into a specific cloud, or open to alternatives?

## Solution

```csharp
public class StatelessFunction
{
    private static readonly object _initLock = new();
    private static bool _initialised;

    // Runs once per process. Cold start pays this; warm invocations skip.
    public static FunctionContext EnsureInitialised()
    {
        lock (_initLock)
        {
            if (_initialised) return new FunctionContext { IsColdStart = false };
            // Heavy init: load config, open connections, prime caches.
            _initialised = true;
            return new FunctionContext { IsColdStart = true };
        }
    }

    public string Invoke(string input) => $"processed:{input}";
}
```

## Walkthrough

### What happens on a cold start

A serverless function starts as just code in storage. When a request arrives and no instance is warm:

```text
1. Platform allocates a container / VM.       ~100 ms - 5 s
2. Pulls your function code.                   ~100 ms - 1 s
3. Boots the runtime (.NET, Node, Python).     ~200 ms - 2 s
4. JIT-compiles your code.                      ~500 ms - 3 s
5. Runs your init (DI container, config, DB).  user-controlled
6. Invokes your handler.                        per request
```

Total cold-start latency varies hugely:

- **Node.js / Python (interpreted)**: ~200-500 ms.
- **.NET 6+ in-process**: ~500 ms - 2 s.
- **.NET 8 isolated worker**: ~800 ms - 3 s.
- **JVM**: ~2-5 s.
- **Container-based**: ~3-10 s (image pull dominates).

For a user-facing endpoint, even 1 second is awful. The first user after an idle period waits while everyone else's experience is fine. This is the **cold-start problem**.

### Why .NET specifically struggles

.NET cold start has three components:

1. **Runtime startup.** Loading the CLR, host, and BCL.
2. **JIT compilation.** Converting IL to native code on first method call. Tiered compilation helps but the first tier (Tier 0) is still slow.
3. **Reflection / DI / config init.** Most apps spend more time here than on the runtime itself.

Compared to Go / Rust (no runtime, AOT-compiled), .NET starts hundreds of milliseconds slower. Compared to Node.js (interpreted, tiny), .NET is heavier on JIT but lighter on async I/O setup.

### Mitigations, in order of effectiveness

#### 1. Provisioned / Premium plans (AWS Provisioned Concurrency, Azure Premium plan)

Pay to keep instances warm. Pre-warmed instances skip steps 1-4. Cold start ≈ your init time only.

✅ **Most effective**: turns cold-start into a non-issue for user-facing endpoints.
❌ **Costs money**: defeats the "pay only when running" serverless promise.
**When to use**: latency-critical endpoints with predictable baseline load.

#### 2. ReadyToRun (R2R) / NativeAOT

Pre-compile IL to native code at build time. Skip JIT entirely.

```xml
<!-- ReadyToRun -->
<PublishReadyToRun>true</PublishReadyToRun>

<!-- NativeAOT (.NET 8+) -->
<PublishAot>true</PublishAot>
```

- **R2R**: 30-50 % cold-start improvement; binary size grows. Usually the right tradeoff.
- **NativeAOT**: 50-80 % cold-start improvement; constraints on reflection, dynamic loading. Steeper to adopt.

#### 3. Idempotent, lightweight init

The kata's pattern. Init runs once per process; subsequent invocations skip:

```csharp
private static bool _initialised;

public static void EnsureInitialised()
{
    lock (_lock)
    {
        if (_initialised) return;
        // Expensive: DI, DB connections, config loading.
        _initialised = true;
    }
}
```

The `static` field is per-process; warm invocations on the same process see `_initialised == true` and skip. Cold starts pay the full cost.

What goes in init:

- DI container build.
- Database / Redis connection pool warm.
- Configuration parse (appsettings, Key Vault).
- Cached lookup tables.

What does **not** belong in init:

- HTTP client per request (let `IHttpClientFactory` manage).
- Per-invocation logging context.
- Anything that depends on the request.

#### 4. Connection pooling

A function that opens a fresh DB connection per invocation pays the connect-handshake cost on every call. Persist the connection across invocations (in static field) so warm calls reuse:

```csharp
private static readonly Lazy<DbConnection> _conn = new(() =>
{
    var c = new SqlConnection(...);
    c.Open();
    return c;
});
```

The platform may recycle the process every N minutes; the lazy re-initialises naturally.

#### 5. Smaller deployment package

Pulling 200 MB of binaries takes longer than pulling 20 MB. Each unused dependency is dead weight.

- Use `dotnet publish -c Release -r linux-x64 --self-contained false` (framework-dependent, uses cloud's pre-installed runtime).
- Trim with `<PublishTrimmed>true</PublishTrimmed>` (NativeAOT does this automatically).
- Audit NuGet dependencies.

#### 6. Keep-warm pings

A scheduled CRON pings your function every N minutes to keep an instance alive.

```yaml
# Azure Functions
schedule: "0 */5 * * * *"   # every 5 minutes
function: KeepWarm
```

✅ Cheap: 5 invocations/minute is rounding-error cost.
❌ Limited: only keeps one instance warm; bursts still cold-start. Multi-instance keeps-warm gets expensive fast.

### When serverless is the wrong choice

- **Sustained high traffic.** At constant 100 req/s, a regular VM/container is far cheaper than serverless billing.
- **Long-running jobs.** Azure Functions cap at 10 minutes (Consumption) or unbounded (Premium). Lambda caps at 15 minutes.
- **Stateful workloads.** Serverless is designed for stateless. Use Durable Functions / Step Functions if you must.
- **Latency-critical user endpoints.** Cold start is a feature flag away from production incidents.

Serverless wins for:

- **Spiky / unpredictable load.** Pay only for actual usage.
- **Event-driven.** Webhooks, queue triggers, scheduled jobs.
- **Glue code.** Small functions connecting bigger systems.

### The hidden cost of "infinite scale"

Serverless platforms scale by spinning up new instances. Each new instance pays a cold start. So spike traffic means many simultaneous cold starts.

For 1000 concurrent requests on a function with no warm instances:
- 1000 cold starts in parallel.
- 1000 fresh DB connections opened.
- The DB sees a connection storm and may rate-limit.
- Cold starts cascade into worse latency for all 1000.

Mitigation: **provisioned concurrency**. Maintain a minimum warm pool sized for expected baseline + safety margin.

### Cold-start observability

Every cold start should emit a metric:

```csharp
ColdStartMetric.Record(initDuration);
```

Trends to watch:
- **% of requests on cold instances.** > 1 % Is concerning for user-facing.
- **p99 cold-start latency.** Should be bounded; growth indicates bloat.
- **Init duration distribution.** Find which init step is slowest.

### Mental model: serverless = cattle, more so

In containers/VMs you can keep one warm and reuse it. In serverless, the platform decides when to spin up and tear down. Your app must handle:

- **Process termination at any time.** Persist state externally.
- **Inconsistent versions during deploy.** Old + new code coexist briefly.
- **Geographic placement.** Each region has its own warm pool.

The architectural choices that follow:
- Stateless handlers.
- Idempotent operations.
- Externalised configuration and state.
- Init that's robust to repeated execution.

## Tradeoffs

Every lever here spends money, build complexity, or both to buy tail latency, and they are not interchangeable.

Provisioned concurrency is the only one that removes cold start rather than shrinking it. Pre-warmed instances skip steps 1 through 4 above, leaving you paying just your own init. It also bills you for idle capacity, which is the exact thing serverless was sold as eliminating. Buy it for latency-critical endpoints with a predictable baseline, and size the pool for that baseline rather than for peak.

Ahead-of-time compilation is the cheapest real win. ReadyToRun takes 30-50 % off cold start for one line in the csproj, at the cost of a larger binary, and that larger binary claws back part of the gain in step 2. NativeAOT takes 50-80 % off but constrains reflection and dynamic loading, so adopting it is a porting exercise rather than a flag flip. Reach for R2R first; treat AOT as a decision about the whole codebase.

Idempotent init is not a tradeoff. It is the precondition that makes a warm instance worth anything. Without the static guard, every invocation rebuilds the DI container and reopens connections, and there is no such thing as a warm call. Holding the connection in a static field matters for the same reason: a fresh TCP plus TLS handshake per invocation costs more than most handlers do.

Keep-warm pings are cheap and mostly a placebo. Five invocations a minute round to nothing on the bill, and they hold exactly one instance alive. A thousand concurrent requests still open a thousand cold instances and a thousand database connections, which is the failure mode that actually pages someone.

Packaging is the lever teams forget. Framework-dependent publishing borrows the runtime the platform already has; self-contained ships all of .NET and can double the package. Container-based functions sit at the far end of the range at 3-10 seconds, because the image pull dominates everything else on the list.

## Alternatives

1. **Container Apps / Azure Container Apps / AWS Fargate.** Serverless containers with longer warm windows.
2. **Kubernetes with HPA.** Full control; more ops cost.
3. **VM with autoscale.** Old-school but predictable.
4. **Edge computing** (Cloudflare Workers, Lambda@Edge): extremely fast cold start (V8 isolates) but limited runtime.
5. **gRPC / persistent connections.** Keep clients connected, eliminate per-request cold start.

## Follow-up Questions

- A function has a 200 ms cold start. Latency p50 is 50 ms. What's p99? (Likely 200+ ms; cold-starts dominate the tail.)
- Why does .NET 8 isolated worker have higher cold start than in-process?
- Provisioned concurrency for 10 instances costs $X/month. Is it worth it? (Compute: cost vs revenue at risk from latency.)
- A function calls another function. Both can cold-start. What's the total worst-case latency?
- For an event-driven function (queue-triggered), does cold start matter? (Less, async tolerates seconds.)

## Common Mistakes

- **Heavy init on every invocation.** Defeats the warm-start benefit.
- **No connection pooling.** TCP handshake on every call.
- **Self-contained deployment.** Ships the .NET runtime; doubles package size.
- **Treating cold start as rare.** Under spiky load, it's most requests.
- **Provisioned concurrency for unpredictable load.** Pays for unused capacity.
- **No metrics.** Slow cold starts go undetected for months.
