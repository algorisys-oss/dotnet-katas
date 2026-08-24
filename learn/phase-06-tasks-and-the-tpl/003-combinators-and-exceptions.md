---
id: "phase-06/003-combinators-and-exceptions"
title: "WhenAll, WhenAny, and Where the Exceptions Go"
phase: 6
sequence: 3
difficulty: "intermediate"
tags: ["task", "whenall", "whenany", "exceptions"]
prerequisites: ["phase-06/001-a-task-is-a-promise"]
estimated_minutes: 14
---

## Concept

`Task.WhenAll` and `Task.WhenAny` are the two combinators you will use constantly, and both
have behaviour that is not obvious from the name.

**`WhenAll`** completes when *every* task has settled. It does **not** short-circuit on the
first failure — the others keep running to completion. If any faulted, the returned Task is
Faulted with an `AggregateException` containing *all* the failures.

**`WhenAny`** completes when the *first* task settles, and hands you that Task (not its
result — you still await it). It does **not** cancel the losers. They keep running, and if
they fault, nobody is watching.

Then there is the awaiting rule that surprises everyone: **`await` on a faulted Task rethrows
the first inner exception, not the `AggregateException`.** That is a deliberate design —
`await` should feel like synchronous code — but it means a `WhenAll` over five failing tasks
surfaces exactly one exception to your `catch`, and the other four are invisible unless you
go looking.

## Key Insight

> `await task` rethrows the *first* inner exception. `task.Wait()` throws the
> `AggregateException`. To see every failure from a `WhenAll`, keep the combined Task and
> read its `.Exception` inside the catch.

:::visual task-combinators

## Experiment

```csharp
static async Task<int> Ok(int ms, int value)   { await Task.Delay(ms); return value; }
static async Task<int> Fail(int ms, string m)  { await Task.Delay(ms); throw new InvalidOperationException(m); }

// 1. WhenAll surfaces only the FIRST exception through await.
var all = Task.WhenAll(Ok(50, 1), Fail(20, "first"), Fail(80, "second"));
try { await all; }
catch (Exception ex) { Console.WriteLine($"caught via await : {ex.GetType().Name}: {ex.Message}"); }

// 2. The combined Task still holds all of them.
Console.WriteLine($"inner count      : {all.Exception!.InnerExceptions.Count}");
foreach (var e in all.Exception.InnerExceptions) Console.WriteLine($"  - {e.Message}");

// 3. WhenAny returns the winning TASK; the losers keep going.
var slow = Ok(500, 99);
var fast = Ok(50, 7);
var winner = await Task.WhenAny(slow, fast);
Console.WriteLine($"winner result    : {await winner}");
Console.WriteLine($"loser status     : {slow.Status}   <- still running");

// 4. WhenAll preserves ORDER of results, not completion order.
var ordered = await Task.WhenAll(Ok(150, 1), Ok(50, 2), Ok(100, 3));
Console.WriteLine($"WhenAll results  : {string.Join(",", ordered)}");
```

## Expected Output

```
caught via await : InvalidOperationException: first
inner count      : 2
  - first
  - second
winner result    : 7
loser status     : WaitingForActivation   <- still running
WhenAll results  : 1,2,3
```

The `catch` saw one exception; the Task held two. And `WhenAll` returned results in
*argument* order even though task 2 finished first — a small guarantee that saves a lot of
correlation code.

## Challenge

1. Rewrite the catch as `catch (Exception) when (all.Exception is { } agg)` and log every
   inner exception. Compare with `all.Exception.Flatten()` when tasks are nested.
2. Build `WhenAnyAndCancelTheRest`: run N tasks with a shared `CancellationTokenSource`,
   `WhenAny` them, then cancel and `await Task.WhenAll(...)` in a try/catch to observe the
   cancellations cleanly.
3. `Task.WhenAll` over 100,000 tasks — measure the allocation. Then use
   `Parallel.ForEachAsync` with `MaxDegreeOfParallelism` instead. When does the second matter?

## Deep Dive

The most common real bug here is **`WhenAny` for a timeout, leaking the loser**:

```csharp
var completed = await Task.WhenAny(operation, Task.Delay(5000));
if (completed != operation) throw new TimeoutException();
```

This works and it leaks. The operation keeps running — holding its connection, its
transaction, its buffer — and if it later throws, that exception is unobserved. The fix is a
`CancellationTokenSource` passed *into* the operation, so a timeout genuinely stops the work.
In .NET 6+, `task.WaitAsync(TimeSpan)` does the plumbing correctly for the awaiting side, and
`CancellationTokenSource.CancelAfter` handles the operation side.

**Unobserved exceptions** are gentler than they used to be. Before .NET 4.5 a faulted Task
that was never awaited crashed the process from the finalizer thread. Now
`TaskScheduler.UnobservedTaskException` fires and the exception is swallowed. That is safer
and it means real failures disappear silently — subscribing to that event and logging is
worth doing in any long-running service.

`Task.WhenAll` on an `IEnumerable<Task>` enumerates it immediately, which matters if the
sequence is a lazy LINQ query: `items.Select(i => ProcessAsync(i))` starts every task the
moment `WhenAll` enumerates it. That is usually what you want — but it means *all* of them
start at once, with no concurrency limit. For a bounded version, use `Parallel.ForEachAsync`
or a `SemaphoreSlim`.

## Common Mistakes

- **Assuming `WhenAll` stops at the first failure.** It does not; the rest run to completion.
- **Assuming `WhenAny` cancels the losers.** It does not; pass a token.
- **Catching one exception from a `WhenAll` and calling it handled.** Read `.Exception`.
- **`Task.WaitAll` / `.Wait()` instead of `await Task.WhenAll`.** Blocks pool threads and
  throws a differently-shaped exception.
