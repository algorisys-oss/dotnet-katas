---
id: core/018-cancellation-tokens
title: "Why pass CancellationToken everywhere — and how to combine it with a timeout"
topic: core
subtopic: async
difficulty: mid
companies: []
tags: [cancellation, async, timeout, linked-token]
estimated_minutes: 20
---

## Problem

A common Junior-to-Mid interview question:

> "What is a `CancellationToken`, and why should you pass it down to your database queries and HTTP calls?"

Build:

1. A method that respects cancellation (loop checks + token passed to nested awaits).
2. A method that *ignores* the token — show why this is a production bug.
3. A linked token that combines a request-scoped cancel with a timeout.
4. A "fail-fast" parallel pattern where one task's failure cancels its siblings.

## Clarifying Questions

- Is the work CPU-bound or I/O-bound? CPU-bound needs explicit polling; I/O-bound naturally throws via passed-down tokens.
- Should "cancelled" be considered an error or a normal outcome? Affects logging strategy.
- ASP.NET Core: are we using `HttpContext.RequestAborted`? Most APIs should.
- Is partial work acceptable on cancel, or must we roll back? Affects whether to `try/finally` cleanup.

## Solution

```csharp
public static async Task<int> SlowSumAsync(int[] nums, CancellationToken ct)
{
    int total = 0;
    foreach (var n in nums)
    {
        ct.ThrowIfCancellationRequested();   // explicit poll between phases
        await Task.Delay(20, ct);            // pass token down — Delay throws on cancel
        total += n;
    }
    return total;
}

// Combine an outer token with a timeout — whichever fires first wins.
public static async Task<int> WithTimeout(int[] nums, CancellationToken ct, TimeSpan timeout)
{
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(timeout);
    return await SlowSumAsync(nums, cts.Token);
}
```

## Walkthrough

### Why pass tokens down everywhere

In ASP.NET Core, every controller action receives `HttpContext.RequestAborted` — fires when the client disconnects, the request times out, or the host shuts down. If your method doesn't accept a token (or accepts it but doesn't pass it down), the framework can't actually stop the work.

Imagine a 30-second report generation. The user closes the tab at second 2. Without cancellation, the server keeps running for 28 more seconds — burning CPU, holding a DB connection, charging your cloud bill — for a result no one will read.

```csharp
[HttpGet("report")]
public async Task<IActionResult> Report(CancellationToken ct)   // ← framework supplies this
{
    var data = await _repo.GetAsync(ct);            // pass down to DB query
    var pdf = await _renderer.BuildAsync(data, ct);  // pass down to template engine
    return File(pdf, "application/pdf");
}
```

If `_repo.GetAsync` and `_renderer.BuildAsync` accept the token and pass it to *their* nested awaits, cancellation propagates all the way down to the SQL query and the file write — the entire pipeline aborts within milliseconds when the client disconnects.

### Two ways to honour a token inside a method

**1. Explicit poll** — `ct.ThrowIfCancellationRequested()` at the top of each loop iteration or major phase. Throws `OperationCanceledException` if the token is signalled. Required for CPU-bound work where there are no awaits to piggyback on.

**2. Pass it to nested awaits** — `await Task.Delay(ms, ct)`, `await stream.ReadAsync(buf, ct)`, `await dbContext.SaveChangesAsync(ct)`. Each of these throws `OperationCanceledException` if the token fires while waiting. Cheaper than polling (no extra check overhead), and more responsive (cancellation observed immediately, not at the next iteration).

Most real methods do both: pass the token down for I/O, poll explicitly between phases of CPU work.

### Linked tokens — combining timeout with caller's cancel

```csharp
using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
cts.CancelAfter(TimeSpan.FromSeconds(10));
await DoWork(cts.Token);
```

The linked CTS fires when *either*:

- The outer `ct` is signalled (e.g., client disconnect).
- The 10-second timeout elapses.

This is the canonical pattern for "respect the caller's cancel AND impose my own deadline". Without it, you'd need a manual race between two `Task.Delay` operations.

The `using` is important — disposing the linked CTS releases timer resources promptly. Forgetting it doesn't break correctness but leaks timer slots.

### `OperationCanceledException` is normal flow, not failure

Code that catches `Exception` to log "something went wrong" should specifically allow `OperationCanceledException` through — it's how cancellation propagates. Logging it as an error pollutes alerts.

```csharp
try { await DoWork(ct); }
catch (OperationCanceledException) when (ct.IsCancellationRequested)
{
    // expected — caller cancelled. Don't log as error.
    throw;
}
catch (Exception ex)
{
    _log.Error(ex, "actual failure");
    throw;
}
```

Note `ct.IsCancellationRequested` in the filter — `OperationCanceledException` can fire from *other* tokens too (e.g., a nested timeout). Filtering on the token tells you whether *this* layer caused it.

### "Fail-fast" parallel: one task fails, cancel siblings

When you fan out to 5 concurrent operations and one fails, the other 4 keep running by default. That's wasteful — they can't change the outcome (the overall operation has already failed). Use a linked CTS to broadcast cancellation:

```csharp
using var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
var tasks = inputs.Select(i => workItem(i, cts.Token)).ToArray();
try { return await Task.WhenAll(tasks); }
catch
{
    cts.Cancel();   // tell siblings to stop
    throw;
}
```

The kata's `Concurrent_map_cancels_siblings_when_one_fails` test verifies that when one task throws, the others observe `OperationCanceledException` and stop early.

### Where it's easy to forget

- **EF Core queries.** `dbContext.Users.ToListAsync(ct)` — pass it. Without the token, the query runs to completion.
- **`HttpClient`.** `await http.GetAsync(url, ct)` — pass it.
- **`Stream`.** `await stream.ReadAsync(buf, 0, n, ct)` — pass it.
- **Background services (`IHostedService`).** Use `stoppingToken` from `ExecuteAsync` for graceful shutdown.

### What `CancellationToken.None` means

Sometimes you have to call a method that requires a token but you have no cancel source. Use `CancellationToken.None` — a sentinel that never fires. This is intentionally explicit: it forces you to think "should this be cancellable?" rather than just defaulting to "no".

## Tradeoffs

- **Polling adds CPU overhead.** `ct.ThrowIfCancellationRequested()` in a tight loop can be measurable; check every N iterations rather than every one.
- **Cancellation is cooperative**, not preemptive. The work checks at convenient points; you cannot force-abort an unresponsive task.
- **Linked tokens cost a small allocation** — the new `CancellationTokenSource`. Negligible per request, measurable at 100k req/s.
- **Cancellation latency depends on the deepest non-cancellable call.** A blocking `Thread.Sleep(60_000)` ignores cancellation entirely.
- **Catching and swallowing `OperationCanceledException`** is occasionally right (cleanup paths) but usually wrong — let it propagate.

## Alternatives

1. **`Task.WaitAsync(timeout)`** (.NET 6+) — simpler when you only need a timeout, no caller cancellation.
2. **`CancellationTokenSource.CreateLinkedTokenSource(token1, token2, ...)`** — combine multiple sources into one.
3. **Polling via `ct.IsCancellationRequested`** — no exception thrown; check and return cleanly. Useful for cleanup paths that mustn't throw.
4. **`Volatile.Read` flags** — anti-pattern. Use `CancellationToken` for cancellation instead of homegrown bool flags.

## Follow-up Questions

- Why is `OperationCanceledException` distinct from `TaskCanceledException`? When does each fire?
- Inside an `async` method, what's the difference between `ct.ThrowIfCancellationRequested()` and `await Task.Delay(0, ct)`?
- A method does CPU-bound work for 30 seconds. How do you make it cancellable without sprinkling polls everywhere?
- How does `HttpClient` propagate cancellation to the underlying socket? (Closes the connection.)
- Why should you never pass `default(CancellationToken)` from an outer scope?

## Common Mistakes

- Accepting `CancellationToken` in your method signature but not passing it down — pure decoration; cancel never reaches the work.
- Catching and swallowing `OperationCanceledException` — caller can't tell why the operation didn't complete.
- Using `Task.Delay(timeout)` then catching `TimeoutException` — `Task.Delay` doesn't throw on timeout; it throws `OperationCanceledException` only if cancelled.
- Sharing one `CancellationTokenSource` across unrelated requests — cancelling one cancels all.
- Forgetting to `using` the `CancellationTokenSource` — leaks timer registrations on `CancelAfter`.
- Passing `CancellationToken.None` "to keep it simple" when you actually have a real token at hand.
