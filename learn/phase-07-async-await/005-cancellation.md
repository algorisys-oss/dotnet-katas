---
id: "phase-07/005-cancellation"
title: "Cancellation Is Cooperative"
phase: 7
sequence: 5
difficulty: "intermediate"
tags: ["cancellation", "cancellationtoken", "timeout", "async"]
prerequisites: ["phase-07/004-async-void-and-fire-and-forget"]
estimated_minutes: 13
---

## Concept

There is no way to stop a running thread in .NET. `Thread.Abort` is gone — it could
interrupt anywhere, including inside a `finally` or a lock, leaving state corrupted.

What replaced it is a **protocol**, not a mechanism:

- A `CancellationTokenSource` owns the state and the `Cancel()` method.
- A `CancellationToken` is a cheap struct handed to anything that might take a while. It can
  only *observe*: `IsCancellationRequested`, `ThrowIfCancellationRequested()`, and
  `Register(callback)`.

`Cancel()` flips a flag and runs the registered callbacks **synchronously on the calling
thread**. Nothing is interrupted. Code that never checks the token simply runs to
completion — the request is "cancelled" and your server is still working on it.

Cancellation surfaces as `OperationCanceledException`, which is deliberately a *different*
kind of exception from a failure: it means "you asked for this", and it should generally not
be logged as an error.

## Key Insight

> A token cannot stop anything. It can only let code that asks find out. Every `await` and
> every loop is a cancellation point you have to opt into.

:::visual cancellation

## Experiment

```csharp
using System.Diagnostics;

static async Task<int> CooperativeAsync(CancellationToken ct)
{
    for (var i = 0; i < 10; i++)
    {
        ct.ThrowIfCancellationRequested();          // the opt-in
        await Task.Delay(50, ct);                   // and again, inside the await
    }
    return 10;
}

static async Task<int> IgnorantAsync(CancellationToken ct)
{
    for (var i = 0; i < 10; i++) await Task.Delay(50);   // token never used
    return 10;
}

var sw = Stopwatch.StartNew();
using (var cts = new CancellationTokenSource(120))
{
    try { await CooperativeAsync(cts.Token); }
    catch (OperationCanceledException) { Console.WriteLine($"cooperative cancelled at {sw.ElapsedMilliseconds} ms"); }
}

sw.Restart();
using (var cts = new CancellationTokenSource(120))
{
    await IgnorantAsync(cts.Token);
    Console.WriteLine($"ignorant ran to completion at {sw.ElapsedMilliseconds} ms — token ignored");
}

// Linking: cancel if EITHER the caller cancels or our timeout fires.
using var caller = new CancellationTokenSource();
using var timeout = new CancellationTokenSource(100);
using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token, timeout.Token);
sw.Restart();
try { await Task.Delay(5000, linked.Token); }
catch (OperationCanceledException)
{
    Console.WriteLine($"linked cancelled at {sw.ElapsedMilliseconds} ms " +
                      $"(caller={caller.IsCancellationRequested}, timeout={timeout.IsCancellationRequested})");
}

// Registration fires on the thread that calls Cancel().
using var cts2 = new CancellationTokenSource();
cts2.Token.Register(() => Console.WriteLine($"callback on thread {Environment.CurrentManagedThreadId}"));
Console.WriteLine($"cancelling from thread {Environment.CurrentManagedThreadId}");
cts2.Cancel();
```

## Expected Output

```
cooperative cancelled at 136 ms
ignorant ran to completion at 506 ms — token ignored
linked cancelled at 99 ms (caller=False, timeout=True)
cancelling from thread 7
callback on thread 7
```

The cooperative version stopped near the deadline. The ignorant version took its full 500 ms
despite the same token and the same 120 ms budget. And the callback ran on the *cancelling*
thread, synchronously.

## Challenge

1. Add a CPU-bound loop with no `await` to `CooperativeAsync`. Cancel during it. Then add
   `ct.ThrowIfCancellationRequested()` inside the loop and measure the difference in response
   time.
2. Register a callback that throws. Register two more after it. Do the others still run?
   Where does the exception surface?
3. Catch `OperationCanceledException` and check `ex.CancellationToken`. Distinguish "the
   caller cancelled" from "our internal timeout fired" and return a different HTTP status for
   each.

## Deep Dive

**The token belongs in the signature.** A method that can take a while and does not accept a
`CancellationToken` cannot be cancelled by anyone, ever — and cannot be fixed without a
breaking change. The convention is a last parameter,
`CancellationToken cancellationToken = default`.

**Timeouts belong to the caller.** `CancellationTokenSource.CancelAfter(TimeSpan)` and the
`CreateLinkedTokenSource` pattern above let each layer add its own deadline without
overriding the caller's. This is much better than `Task.WhenAny(work, Task.Delay(timeout))`,
which leaves the work running (see phase 06 kata 3).

**Disposal matters more than people expect.** A `CancellationTokenSource` that is registered
against a long-lived token holds the callback alive; failing to dispose linked sources in a
per-request path is a real, slow memory leak. Every `CreateLinkedTokenSource` needs a
`using`.

**Logging**: `OperationCanceledException` from a client disconnect is normal traffic, not an
error. ASP.NET Core gives you `HttpContext.RequestAborted` for exactly this. Log it at
Information, filter it out of your error rate, and make sure your retry policy does not
retry it.

## Common Mistakes

- **Accepting a token and never passing it on.** The most common form of "cancellation does
  not work".
- **`catch (Exception)` swallowing `OperationCanceledException`.** Cancellation becomes
  invisible and the operation looks successful.
- **Not disposing linked token sources.** Slow leak, registered forever on the parent.
- **`Task.Delay(ms)` inside a cancellable loop.** Pass the token: `Task.Delay(ms, ct)`.
- **Treating cancellation as a failure.** It is a requested outcome, not an error to alert on.
