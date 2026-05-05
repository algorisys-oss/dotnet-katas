---
id: web-api/011-structured-logging
title: "Structured logging in .NET — message templates, scopes, and source-generated loggers"
topic: web-api
subtopic: observability
difficulty: mid
companies: []
tags: [logging, structured-logging, ilogger, serilog, source-generator]
estimated_minutes: 20
---

## Problem

Mid-level interview question:

> "How do you implement structured logging in .NET (e.g., using Serilog), and why is it better than plain text logging?"

Build an `OrderService` that demonstrates **three** logging styles and explain when each one is right:

1. ❌ **String interpolation** (`$"Order {id}..."`) — wrong; loses structure.
2. ✅ **Message templates** (`"Order {OrderId}..."`) — the standard.
3. ⭐ **Source-generated `[LoggerMessage]`** — zero-allocation, build-time.

Also show **scopes** for adding correlation properties (trace id, user id) to all logs inside a block.

## Clarifying Questions

- Are we using `Microsoft.Extensions.Logging` directly or Serilog?
- Is the sink JSON-shaped (Seq, Elastic, OpenTelemetry) or text? Affects whether structure matters.
- Is performance a concern (high-frequency log calls)? Source-gen pays off.
- Are we using log scopes or distributed tracing for correlation?

## Solution

```csharp
public partial class OrderService
{
    private readonly ILogger<OrderService> _log;

    // BAD — interpolation loses structure.
    public void PlaceOrderBad(OrderPlaced o) =>
        _log.LogInformation($"Order placed: id={o.OrderId} customer={o.Customer}");

    // GOOD — message template; sinks index OrderId, Customer separately.
    public void PlaceOrder(OrderPlaced o) =>
        _log.LogInformation("Order placed: id={OrderId} customer={Customer} amount={Amount}",
            o.OrderId, o.Customer, o.Amount);

    // BETTER — source-generated; no allocation when log level is filtered out.
    [LoggerMessage(EventId = 1001, Level = LogLevel.Information,
        Message = "Order placed: id={OrderId} customer={Customer} amount={Amount}")]
    public partial void LogOrderPlaced(int OrderId, string Customer, decimal Amount);
}
```

## Walkthrough

### Why string interpolation is wrong

```csharp
_log.LogInformation($"Order placed: id={order.OrderId}");
```

Looks fine. **Compiles** to:

```csharp
_log.LogInformation(string.Format("Order placed: id={0}", order.OrderId));
```

The logger receives **one opaque string**. It cannot tell what `order.OrderId` was — that information is gone. So:

- The sink can't index `OrderId` as a queryable column.
- You can't filter logs by `OrderId = 42` in Seq / Elastic / Application Insights.
- Every log entry has a unique message text — you can't aggregate "how many 'Order placed' events?".
- The string is built **even when the log level is filtered out** — wasted CPU and allocations.

### Why message templates are right

```csharp
_log.LogInformation("Order placed: id={OrderId} customer={Customer}",
    order.OrderId, order.Customer);
```

The logger receives:

- **Template**: `"Order placed: id={OrderId} customer={Customer}"` (constant string, can be hashed/aggregated).
- **State**: a list of `KeyValuePair<string, object?>` mapping each named placeholder to its value.

Sinks can:

- **Group by template**: "we saw 1.2M 'Order placed' events today".
- **Filter by property**: `OrderId == 42`, `Customer == "alex"`.
- **Format on render**: produce text for console, JSON for Elastic, all from the same call.

The kata's `Template_logging_preserves_structured_properties` test inspects `entry.State` and verifies `OrderId`, `Customer`, `Amount` are all there as named properties.

### Source-generated loggers — `[LoggerMessage]`

```csharp
[LoggerMessage(EventId = 1001, Level = LogLevel.Information,
    Message = "Order placed: id={OrderId} customer={Customer}")]
public partial void LogOrderPlaced(int OrderId, string Customer);
```

The .NET source generator (since .NET 6) emits compiled code that:

- **Skips the call entirely** when the level is filtered out (no allocations, no string formatting).
- Uses **typed parameters** — no boxing of `int`, `decimal` (huge for hot paths).
- Generates a **stable EventId** that ops can query.

For high-frequency logs (per request, per loop iteration), source-gen reduces allocations by ~5× and CPU by ~2× over the template form.

The cost: tiny. `partial` method declaration + analyser. Use it for any log that fires more than 1k times/second.

### Log scopes — correlation properties

```csharp
using (_log.BeginScope("TraceId={TraceId} UserId={UserId}", traceId, userId))
{
    _log.LogInformation("Step 1: validate");   // automatically tagged with TraceId, UserId
    _log.LogInformation("Step 2: persist");
}
```

Every log inside the `using` block carries the scope's properties. Sinks attach them as additional fields. Trace a single request across 50 log lines by querying `TraceId = "abc-123"`.

ASP.NET Core opens an automatic scope per request with the request id and connection id. `Activity.Current` (W3C trace context) automatically propagates `TraceId` and `SpanId` if you've enabled distributed tracing.

### Choice of provider — `ILogger` vs Serilog vs NLog

`Microsoft.Extensions.Logging`'s `ILogger<T>` is the abstraction every modern .NET app uses. Underneath, you plug a provider:

- **Console** (built in) — for local dev.
- **Serilog** — most popular structured logger; sinks for everything (Seq, Elastic, file, OTel).
- **NLog** — older, still supported; XML config heavy.
- **OpenTelemetry Logs** — emerging standard; pairs naturally with traces and metrics.

Code stays portable across providers — you only inject `ILogger<T>`. The provider is configured at startup:

```csharp
builder.Logging.ClearProviders().AddSerilog(new LoggerConfiguration()
    .WriteTo.Console()
    .WriteTo.Seq("http://seq:5341")
    .CreateLogger());
```

### What goes into a log line

Good:

```text
level     INFO
ts        2026-05-05T10:23:45.123Z
template  "Order placed: id={OrderId} customer={Customer} amount={Amount}"
props     OrderId=42  Customer="alex"  Amount=1500
scope     TraceId="b9d4..."  UserId=7
event_id  1001
category  OrderService
```

Each property is queryable. Operators can:

- "Show me all 1500-rupee orders today" — filter by `Amount = 1500`.
- "What did request `b9d4...` do?" — filter by `TraceId`.
- "Where are we seeing 'Order placed' events?" — group by `category`.

### What does NOT go in logs

- **Passwords, tokens, PII, card numbers.** Either redact at the source or use Serilog's `Destructure` policies.
- **Whole request bodies** unless you've sanitised them.
- **Stack traces in INFO** — reserve for ERROR / WARN.

### Log levels — when to use which

| Level       | When                                                               |
|-------------|--------------------------------------------------------------------|
| `Trace`     | Per-iteration debug. Off by default in prod.                        |
| `Debug`     | Per-request inputs/outputs. On in dev, off in prod.                 |
| `Information` | Business events: "order placed", "user signed up".                |
| `Warning`   | Recoverable problem: retry succeeded, slow query, degraded mode.    |
| `Error`     | Failed to do the thing the user asked for. Throws bubble up.        |
| `Critical`  | Application instability: DB unreachable, OOM imminent.              |

Information is the busy level — most events live there. If you find yourself logging Errors that are actually recoverable, downgrade to Warning.

## Tradeoffs

- **Templates over interpolation** — non-negotiable for structured sinks.
- **Source-gen for hot paths** — measure your logging cost first; for low-frequency events, plain templates are fine.
- **Scopes for cross-cutting concerns** — request id, tenant id, trace id. Don't repeat them on every log call.
- **Serilog vs ILogger directly** — Serilog has richer destructuring (e.g., `@order` syntax to dump the whole object). Worth it for complex domain types.
- **Don't log too much.** Logging is cheap per call but expensive in aggregate (storage, query time). Audit log volume monthly.

## Alternatives

1. **OpenTelemetry Logging** — emerging standard; integrates with traces and metrics. Roadmap pick for new platforms.
2. **`Serilog.Expressions`** — runtime filter syntax; useful for dynamic log routing.
3. **`Microsoft.Extensions.Logging.Console` only** — for tiny apps; lacks structured query but is zero-config.
4. **Distributed tracing instead of logs** for cross-service correlation. Logs become breadcrumbs; traces show the timeline.

## Follow-up Questions

- A request id is in the scope; does `_log.LogError(ex, "...")` include it? (Yes — scopes wrap all calls inside their `using`.)
- Why is `_log.LogInformation("user {0}", id)` (positional `{0}`) discouraged? (Loses semantic name; reduces query value.)
- For 10k logs/sec, how do you keep the logger from becoming the bottleneck? (Async sinks, batched writes, sampling.)
- How do you redact secrets in logs without per-call effort? (Serilog `Destructure.ByTransforming<T>(...)`; custom enricher.)
- The same template `"Order placed"` appears in 5 services. How do you tell them apart? (Category — `ILogger<MyService>`.)

## Common Mistakes

- `LogInformation($"...")` — string interpolation.
- `LogInformation("user " + id)` — concatenation; same problem.
- Logging entire entities including PII.
- Logging at `Information` level inside a tight loop — kills storage.
- Using `Console.WriteLine` "just for debug" — bypasses the configured logger; never makes it to the sink.
- Forgetting to dispose log scopes — usually not a leak, but the property never gets cleared.
