---
id: web-api/010-ihostedservice-background
title: "Run a background worker in ASP.NET Core — IHostedService and BackgroundService"
topic: web-api
subtopic: hosting
difficulty: mid
companies: []
tags: [ihostedservice, backgroundservice, queue, channel, hosting]
estimated_minutes: 25
---

## Problem

Two interview questions in one kata:

1. **How do you safely run a background task in ASP.NET Core (e.g., sending an email after an API response)?**
2. **How do you implement a background worker service using `IHostedService`?**

Build:

- `HeartbeatService` — minimal `IHostedService` showing Start/Stop hooks.
- `CounterBackgroundService` — `BackgroundService` long-running loop with graceful shutdown.
- `QueueProcessor` + `TaskQueue` — request handlers enqueue work; the worker drains it asynchronously.

## Clarifying Questions

- Is the work **request-scoped** ("send email after this API call") or **server-scoped** ("scrape every 5 minutes")?
- Can the work be lost if the process restarts? If no, persist it (DB, queue, durable storage).
- One worker or many? Single `IHostedService` instance vs scaled out.
- Long-running or quick burst? Affects whether you use `BackgroundService` or just `Task.Run`.

## Solution

```csharp
// Pattern: queue from request handler, drain in background worker.
public class TaskQueue
{
    private readonly Channel<Func<CancellationToken, Task>> _queue =
        Channel.CreateUnbounded<Func<CancellationToken, Task>>();

    public ValueTask EnqueueAsync(Func<CancellationToken, Task> work) =>
        _queue.Writer.WriteAsync(work);

    public IAsyncEnumerable<Func<CancellationToken, Task>> ReadAllAsync(CancellationToken ct) =>
        _queue.Reader.ReadAllAsync(ct);
}

public class QueueProcessor : BackgroundService
{
    private readonly TaskQueue _queue;
    public QueueProcessor(TaskQueue queue) => _queue = queue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var work in _queue.ReadAllAsync(stoppingToken))
            {
                await work(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { /* graceful shutdown */ }
    }
}

// Registration:
services.AddSingleton<TaskQueue>();
services.AddHostedService<QueueProcessor>();

// Use from a controller / minimal endpoint:
app.MapPost("/orders", async (OrderDto dto, TaskQueue queue) =>
{
    await queue.EnqueueAsync(async ct => await SendConfirmationEmail(dto, ct));
    return Results.Accepted();
});
```

## Walkthrough

### Why "fire and forget" inside a request handler is wrong

```csharp
[HttpPost]
public IActionResult Submit(...)
{
    _ = Task.Run(async () => await SendEmailAsync());   // FIRE AND FORGET — bad
    return Ok();
}
```

What goes wrong:

- **The HTTP request scope dies** as soon as `Ok()` returns. Anything in `SendEmailAsync` that uses request-scoped services (DbContext, IHttpClientFactory's named client, ILogger with request-id) hits a disposed scope.
- **Exceptions vanish.** `Task.Run` returns a Task; nobody observes it. Errors are silently swallowed (or in pre-.NET 5, crashed the process via `UnobservedTaskException`).
- **Graceful shutdown ignores it.** When the host stops, the in-flight `Task.Run` keeps running until it hits a non-cancellable wait or the process is killed.

The right way is to push work into a **process-lifetime worker** that:

1. Has its own DI scope (long-lived singleton, or creates a scope per work item).
2. Observes `stoppingToken` for graceful shutdown.
3. Catches and logs exceptions properly.

### `IHostedService` — the raw lifecycle hook

```csharp
public interface IHostedService
{
    Task StartAsync(CancellationToken cancellationToken);   // called on host start
    Task StopAsync(CancellationToken cancellationToken);    // called on graceful shutdown
}
```

Use this when the lifecycle hooks are all you need (open/close a connection, register/unregister with a service registry).

`StartAsync` should return quickly. If it blocks, the host start blocks. For long-running work, kick off a `Task.Run` from inside `StartAsync` — but you'll quickly want `BackgroundService` instead.

### `BackgroundService` — the loop convenience base

```csharp
public abstract class BackgroundService : IHostedService
{
    protected abstract Task ExecuteAsync(CancellationToken stoppingToken);
}
```

Override `ExecuteAsync`. The framework:

- Calls `ExecuteAsync` from `StartAsync` and stores the returned Task.
- On shutdown, signals `stoppingToken` (via the `IHostApplicationLifetime`) and waits for `ExecuteAsync` to complete (or hit the shutdown timeout, default 30s, then aborts).

The `stoppingToken` is the lifeline. Inside `ExecuteAsync`:

- Pass it to every `await` — `Task.Delay`, HTTP calls, DB queries.
- Catch `OperationCanceledException when (stoppingToken.IsCancellationRequested)` if you have post-loop cleanup that mustn't surface the exception to the host.

```csharp
protected override async Task ExecuteAsync(CancellationToken stoppingToken)
{
    while (!stoppingToken.IsCancellationRequested)
    {
        try { await DoWorkAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        catch (Exception ex)
        {
            _log.Error(ex, "background work failed; continuing");
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);   // backoff
        }
    }
}
```

Note the **outer try around each iteration** — one bad work item shouldn't kill the whole worker. The inner cancellation check breaks the loop on shutdown without surfacing the cancellation as an error.

### The queue pattern — the right way to fire-and-forget from a request

```text
Request thread:                   Background worker:
                                   ─────────────────
POST /orders                       loop:
  Save order to DB                   await foreach (work in queue.ReadAll(ct))
  queue.EnqueueAsync(emailWork)        await work(ct)
  return Accepted()                    log success
                                   end loop
```

The request returns fast. The work is buffered in a `Channel<T>`. The worker drains the channel at its own pace. Crucially:

- **The work item closes over its own dependencies**, captured at enqueue time. Don't rely on request-scoped services.
- **The channel is unbounded by default** — under load, memory grows. Use `Channel.CreateBounded(capacity)` with a back-pressure policy (`Wait`, `DropNewest`, `DropOldest`) for production.
- **Exceptions in the work item must be caught inside the worker** — otherwise one bad item kills the loop.

For richer scenarios (priorities, retry, persistence), use a real queue: Hangfire, Quartz.NET, MassTransit, or a managed queue like Azure Service Bus.

### DI lifetime — the scope trap

`BackgroundService` is registered as a **singleton** by `AddHostedService`. So it can't take scoped dependencies (DbContext, Identity context) directly:

```csharp
// WRONG — scoped service injected into singleton.
public QueueProcessor(MyDbContext db) { ... }   // crashes at startup
```

Right pattern: inject `IServiceProvider`, create a scope per work item.

```csharp
public QueueProcessor(IServiceProvider sp) { _sp = sp; }

protected override async Task ExecuteAsync(CancellationToken stoppingToken)
{
    await foreach (var work in _queue.ReadAllAsync(stoppingToken))
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MyDbContext>();
        await work(db, stoppingToken);
    }
}
```

### Graceful shutdown timing

When the host shuts down (Ctrl+C, SIGTERM, `IHostApplicationLifetime.StopApplication`):

1. `stoppingToken` is signalled.
2. Each `IHostedService.StopAsync` is called in **reverse registration order**.
3. The host waits up to `HostOptions.ShutdownTimeout` (default 30s).
4. If services don't return, the process is killed.

For long-running operations (file uploads in progress, in-flight HTTP calls), respect the deadline. Don't `await` arbitrary work in `StopAsync`; finish active in-flight items and abandon the rest.

## Tradeoffs

- **`BackgroundService` for the typical "run forever, do work" pattern** — easier than raw `IHostedService`.
- **`Channel<T>` for in-process queues** — simple, fast, supports backpressure.
- **External queue (Hangfire / Service Bus)** — when work must survive process restarts.
- **One worker** is the simplest scaling story; for parallel processing, register multiple `IHostedService` instances or use `Parallel.ForEachAsync` inside one.
- **Singleton constraint forces explicit scoping.** A few extra lines per work item; prevents bugs.

## Alternatives

1. **Hangfire** — persistent background jobs with retries, dashboards, scheduling. Heavier; right when you need durability.
2. **Quartz.NET** — cron-style scheduling. Right when you need named recurring jobs.
3. **MassTransit / NServiceBus** — full message-bus solutions for distributed work.
4. **`PeriodicTimer` (.NET 6+)** — clean way to do "every N seconds" inside a `BackgroundService`.
5. **`ConcurrentQueue<T>` + `ManualResetEventSlim`** — pre-Channel pattern. Use Channels in new code.

## Follow-up Questions

- A worker logs an exception every 30 seconds for the same bug. How do you stop it from filling logs? (Circuit breaker / exponential backoff.)
- The shutdown timeout passes and the worker is still draining. What happens to in-flight work?
- How do you scale a worker to use 4 threads in parallel inside one process?
- For zero data loss across restarts, what changes? (Persist to DB or external queue.)
- Why is `BackgroundService` registered as a singleton, not transient?

## Common Mistakes

- `Task.Run` from a controller — fire-and-forget that loses exceptions and leaks past shutdown.
- Injecting `DbContext` directly into `BackgroundService` — scoped-into-singleton crash.
- Not passing `stoppingToken` through to inner awaits — shutdown hangs for the timeout.
- Catching `Exception` in the inner work but not the outer loop — one bad item can crash the worker.
- Unbounded channels in production — under spike load, RAM explodes.
- `await foreach` without cancellation — graceful shutdown stalls forever.
