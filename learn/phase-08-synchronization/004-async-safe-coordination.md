---
id: "phase-08/004-async-safe-coordination"
title: "Coordination Primitives That Survive an await"
phase: 8
sequence: 4
difficulty: "advanced"
tags: ["semaphoreslim", "async", "synchronization", "throttling"]
prerequisites: ["phase-08/002-locks-and-contention"]
estimated_minutes: 14
---

## Concept

Most of the classic synchronization primitives are **thread-affine** or **blocking**, which
makes them unusable in async code:

| Primitive | Blocks a thread? | Thread-affine? | Async-safe? |
|---|---|---|---|
| `lock` / `Monitor` | yes | yes | **no** — will not compile around `await` |
| `Mutex` | yes | yes | no |
| `ReaderWriterLockSlim` | yes | yes (recursion tracking) | no |
| `ManualResetEventSlim` | yes | no | no |
| `SemaphoreSlim.WaitAsync` | **no** | no | **yes** |
| `TaskCompletionSource` | no | no | **yes** |
| `Channel<T>` | no | no | **yes** |
| `AsyncLock` (custom, over `SemaphoreSlim`) | no | no | yes |

`SemaphoreSlim` is the workhorse. It counts permits rather than tracking an owner, so
`WaitAsync` and `Release` may happen on different threads — exactly what `await` requires.
`SemaphoreSlim(1, 1)` is a mutual-exclusion lock; `SemaphoreSlim(n)` is a concurrency
throttle.

The price is that it is **not reentrant**. A method that takes the semaphore and calls
another method that takes the same semaphore deadlocks against itself — permanently, with no
exception. `lock` would have let that through.

## Key Insight

> `SemaphoreSlim` counts permits, not owners. That is why it works across an `await`, and it
> is also why it will deadlock against itself if you re-enter.

## Experiment

```csharp
using System.Diagnostics;

// 1. Mutual exclusion across awaits.
var gate = new SemaphoreSlim(1, 1);
var log = new List<string>();

async Task CriticalAsync(int id)
{
    await gate.WaitAsync();
    try
    {
        log.Add($"enter {id}");
        await Task.Delay(20);              // an await INSIDE the critical section
        log.Add($"exit  {id}");
    }
    finally { gate.Release(); }            // finally is mandatory
}

await Task.WhenAll(Enumerable.Range(0, 4).Select(CriticalAsync));
Console.WriteLine(string.Join(" | ", log));

// 2. Throttling: at most 3 concurrent, but all 12 progress.
var throttle = new SemaphoreSlim(3);
var peak = 0; var current = 0;
var sw = Stopwatch.StartNew();
await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
{
    await throttle.WaitAsync();
    try
    {
        var now = Interlocked.Increment(ref current);
        InterlockedMax(ref peak, now);
        await Task.Delay(50);
    }
    finally { Interlocked.Decrement(ref current); throttle.Release(); }
}));
Console.WriteLine($"12 items, max concurrency {peak}, took {sw.ElapsedMilliseconds} ms");

// 3. TaskCompletionSource as an async manual-reset event.
var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
_ = Task.Run(async () => { await Task.Delay(60); signal.SetResult(); });
sw.Restart();
await signal.Task;
Console.WriteLine($"awaited a signal without blocking, after {sw.ElapsedMilliseconds} ms");

static void InterlockedMax(ref int target, int value)
{
    int current;
    while ((current = Volatile.Read(ref target)) < value)
        if (Interlocked.CompareExchange(ref target, value, current) == current) return;
}
```

## Expected Output

```
enter 0 | exit  0 | enter 1 | exit  1 | enter 2 | exit  2 | enter 3 | exit  3
12 items, max concurrency 3, took 204 ms
awaited a signal without blocking, after 62 ms
```

No interleaving in case 1 — every enter is immediately followed by its own exit, even though
there is an `await` in the middle. Case 2 ran 12 items in 4 waves of 3, exactly as
configured.

## Challenge

1. Remove the `finally` and make the body throw on `id == 1`. Watch the whole thing deadlock
   at three permits short. This is why the `try/finally` is not optional.
2. Call `CriticalAsync` from inside itself. It hangs forever. Now write an `AsyncLock` that
   *would* be reentrant using `AsyncLocal<int>` to track depth — and then argue why you
   should not.
3. Use `WaitAsync(TimeSpan, CancellationToken)` and handle both the timeout (returns `false`)
   and cancellation (throws). Which should be an error and which is normal?

## Deep Dive

**`SemaphoreSlim` is the correct throttle for concurrent I/O.** The common problem — "fetch
1,000 URLs but never more than 20 at a time" — has this exact shape, and the two alternatives
are worse: `Parallel.ForEach` blocks a thread per item, and unbounded `Task.WhenAll` opens a
thousand sockets at once. In .NET 6+, `Parallel.ForEachAsync` with `MaxDegreeOfParallelism`
wraps the same pattern more cleanly, and `HttpClient` handler limits provide it at the
transport layer.

**The non-reentrancy is a feature.** Reentrant locks let you lose track of what you hold,
which is precisely how lock-ordering deadlocks are born. A design where re-entry is needed
usually has a layering problem: the public method should take the lock and call a private
method that assumes it is already held.

**`ReaderWriterLockSlim` deserves a warning.** It is thread-affine, so it cannot cross an
await, and it is *slower than a plain lock* unless reads massively dominate — the bookkeeping
costs more than a monitor acquisition. Measure before choosing it, and for async code prefer
an immutable snapshot swapped atomically with `Interlocked.Exchange`: readers take the
current reference with no synchronisation at all, and a writer publishes a whole new object.

Higher-level building blocks worth knowing: `Channel<T>` for producer/consumer (phase 10),
`Lazy<T>` and `AsyncLazy` for one-time initialisation, `Nito.AsyncEx` for `AsyncLock`,
`AsyncManualResetEvent`, and `AsyncCountdownEvent` if you need the full set.

## Common Mistakes

- **`WaitAsync` without `try/finally`.** One exception and the permit leaks. A few of those
  and the system silently stops.
- **`.Wait()` instead of `await WaitAsync()`.** Blocks a pool thread — back to phase 05.
- **Re-entering the same `SemaphoreSlim`.** Deadlock with no exception.
- **Sharing one `SemaphoreSlim` across unrelated resources.** You have coupled two subsystems
  into one bottleneck.
- **Forgetting to dispose it.** `SemaphoreSlim` holds a kernel event once anyone waits.
