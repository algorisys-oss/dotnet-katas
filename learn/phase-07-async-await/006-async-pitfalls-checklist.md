---
id: "phase-07/006-async-pitfalls-checklist"
title: "The Async Pitfalls, Side by Side"
phase: 7
sequence: 6
difficulty: "intermediate"
tags: ["async", "pitfalls", "review", "best-practices"]
prerequisites: ["phase-07/005-cancellation"]
estimated_minutes: 14
---

## Concept

This kata consolidates the phase. Each item is a shape you can recognise in a code review in
under two seconds, and each one maps to a mechanism you have already seen.

| # | Shape | Why it is wrong | Fix |
|---|---|---|---|
| 1 | `.Result` / `.Wait()` | blocks a pool thread; deadlocks under a context | `await` |
| 2 | `async void` | uncatchable, unobservable | `async Task` |
| 3 | `await` in a loop over independent work | N × latency | collect tasks, `WhenAll` |
| 4 | `Task.Run(() => IoAsync())` | burns a thread on threadless work | call it directly |
| 5 | `Thread.Sleep` in async | holds the thread | `await Task.Delay` |
| 6 | no `CancellationToken` | cannot be stopped | add the parameter, pass it down |
| 7 | `async` with no `await` | state machine for nothing | make it synchronous |
| 8 | `return await x;` as the whole body | extra state machine | `return x;` |
| 9 | `lock` around an `await` | does not compile — and the intent is wrong | `SemaphoreSlim` |
| 10 | `Parallel.ForEach` over async work | one blocked thread per item | `Parallel.ForEachAsync` |

Number 8 has an exception worth knowing: inside a `using`, a `try/finally`, or when you need
the exception's stack trace to include this frame, `return await` is correct.

## Key Insight

> Almost every async bug is one of: blocking a thread, losing an exception, or serialising
> work that could overlap.

## Experiment

```csharp
using System.Diagnostics;

static async Task<int> IoAsync(int ms) { await Task.Delay(ms); return ms; }

var sw = Stopwatch.StartNew();

// #3 — serialised
sw.Restart();
var total = 0;
foreach (var i in Enumerable.Range(0, 10)) total += await IoAsync(50);
Console.WriteLine($"3. sequential loop      : {sw.ElapsedMilliseconds,5} ms");

sw.Restart();
total = (await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => IoAsync(50)))).Sum();
Console.WriteLine($"   WhenAll              : {sw.ElapsedMilliseconds,5} ms");

// #10 — Parallel.ForEach blocks a thread per item; ForEachAsync does not.
sw.Restart();
Parallel.ForEach(Enumerable.Range(0, 20), _ => IoAsync(50).Wait());
Console.WriteLine($"10. Parallel.ForEach     : {sw.ElapsedMilliseconds,5} ms  threads={ThreadPool.ThreadCount}");

sw.Restart();
await Parallel.ForEachAsync(Enumerable.Range(0, 20),
    new ParallelOptions { MaxDegreeOfParallelism = 20 },
    async (_, ct) => await IoAsync(50));
Console.WriteLine($"    Parallel.ForEachAsync: {sw.ElapsedMilliseconds,5} ms  threads={ThreadPool.ThreadCount}");

// #9 — a lock cannot span an await; a semaphore can.
var gate = new SemaphoreSlim(1, 1);
var order = new List<int>();
await Task.WhenAll(Enumerable.Range(0, 5).Select(async i =>
{
    await gate.WaitAsync();
    try { await Task.Delay(10); order.Add(i); }
    finally { gate.Release(); }
}));
Console.WriteLine($"9. semaphore serialised : {order.Count} items, no interleaving");

// #8 — elide when there is nothing to do around the await.
static Task<int> Elided(int ms) => IoAsync(ms);              // no state machine
static async Task<int> NotElided(int ms) => await IoAsync(ms); // one extra
Console.WriteLine($"8. both return {await Elided(1)} and {await NotElided(1)}");
```

## Expected Output

```
3. sequential loop      :   514 ms
   WhenAll              :    61 ms
10. Parallel.ForEach     :    69 ms  threads=23
    Parallel.ForEachAsync:    63 ms  threads=23
9. semaphore serialised : 5 items, no interleaving
8. both return 1 and 1
```

Every pair is the same work. The difference is entirely whether threads were held and whether
operations overlapped.

## Challenge

1. Write the `lock (x) { await ... }` version of #9 and read the compiler error. Why is this
   one of the few cases where the compiler can prevent the bug outright?
2. Take #4 and measure `ThreadPool.ThreadCount` before and after with 200 items. Quantify the
   waste.
3. Add an analyzer: enable `CA2007` (ConfigureAwait), `CA1849` (call async methods when in an
   async method), and `VSTHRD103`. Run it over your own repository and count the hits.

## Deep Dive

**Why `lock` cannot contain an `await`** is worth understanding rather than memorising.
`Monitor` is *thread-affine*: the thread that entered must be the thread that exits. An
`await` may resume on a different thread, which would attempt to release a lock it never
took — a `SynchronizationLockException` at best, corruption at worst. The compiler forbids
it outright. `SemaphoreSlim` has no thread affinity: it counts permits rather than tracking
an owner, so `WaitAsync` and `Release` may happen on different threads. That freedom is also
why a semaphore will not save you from a missing `finally` — it is not reentrant and it does
not unwind automatically.

**`return await` elision** has a real cost either way. Eliding removes a state machine and a
Task allocation. Keeping it means this frame appears in the exception's stack trace, and it
is *mandatory* inside `using`/`try` — eliding there returns the task before the `finally`
runs, disposing the resource while the operation is still using it. That specific mistake
produces `ObjectDisposedException` from code that looks obviously correct.

The analyzers in challenge 3 are the highest-value change in this whole phase. Most of these
ten shapes are mechanically detectable, and turning them into build warnings stops them at
the point of writing rather than at 3am.

## Common Mistakes

- **Treating this list as style.** Items 1, 2, 4, 5, and 10 are throughput and correctness
  bugs, not preferences.
- **Eliding `return await` inside a `using`.** The resource is disposed before the task
  completes.
- **Reaching for `SemaphoreSlim` without `try/finally`.** One exception and the permit is
  gone forever.
- **Using `Parallel.ForEach` because the work is "parallel".** If it awaits, it is
  concurrent, not parallel.
