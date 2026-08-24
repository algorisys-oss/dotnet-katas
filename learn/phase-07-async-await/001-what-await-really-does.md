---
id: "phase-07/001-what-await-really-does"
title: "What await Really Does"
phase: 7
sequence: 1
difficulty: "beginner"
tags: ["async", "await", "concurrency"]
prerequisites: ["phase-06/001-a-task-is-a-promise"]
estimated_minutes: 12
---

## Concept

`await` does four things, in order:

1. Call `GetAwaiter()` on the operand.
2. Check `IsCompleted`. **If true, keep running synchronously** — no suspension, no thread
   hop, no allocation.
3. If false, register the rest of the method as a continuation and **return** to the caller.
4. When the operation completes, the continuation runs and `GetResult()` produces the value
   or rethrows the exception.

Two things follow immediately, and both are counter-intuitive.

**An async method starts synchronously.** Everything before the first `await` — including
argument validation — runs on the calling thread, right now. The method only returns to its
caller when it hits an `await` on something incomplete.

**`await` does not start anything.** The operation is already running by the time you await
it. `await` is the point where you say "I need the answer now."

That second point is the whole difference between sequential and concurrent async code.

## Key Insight

> `await` does not start work; it *waits for* work that already started. Where you put the
> `await` decides whether operations overlap.

:::visual await-flow

:::visual sequential-vs-parallel

## Experiment

```csharp
using System.Diagnostics;

static async Task<int> FetchAsync(string name, int ms)
{
    Console.WriteLine($"  {name} starting on thread {Environment.CurrentManagedThreadId}");
    await Task.Delay(ms);
    return ms;
}

Console.WriteLine("--- sequential: await immediately ---");
var sw = Stopwatch.StartNew();
var a1 = await FetchAsync("A", 200);
var b1 = await FetchAsync("B", 200);
Console.WriteLine($"total: {sw.ElapsedMilliseconds} ms\n");

Console.WriteLine("--- concurrent: start both, then await ---");
sw.Restart();
var ta = FetchAsync("A", 200);       // running now
var tb = FetchAsync("B", 200);       // running now, alongside A
var a2 = await ta;
var b2 = await tb;
Console.WriteLine($"total: {sw.ElapsedMilliseconds} ms\n");

// A completed Task does not suspend at all — same thread throughout.
Console.WriteLine($"before: thread {Environment.CurrentManagedThreadId}");
await Task.CompletedTask;
Console.WriteLine($"after completed await: thread {Environment.CurrentManagedThreadId}");
await Task.Delay(1);
Console.WriteLine($"after real await:      thread {Environment.CurrentManagedThreadId}");
```

## Expected Output

```
--- sequential: await immediately ---
  A starting on thread 1
  B starting on thread 5
total: 411 ms

--- concurrent: start both, then await ---
  A starting on thread 5
  B starting on thread 5
total: 201 ms

before: thread 7
after completed await: thread 7
after real await:      thread 7
```

Same two operations, same total work, half the wall time. In the concurrent version both
methods printed "starting" on **the same thread**, before either await returned — proof that
an async method runs synchronously up to its first suspension. In the sequential version they
print on different threads, because the second call only happens after the first await
resumed somewhere else. And awaiting `Task.CompletedTask` did not change the thread at all,
because it never suspended.

## Challenge

1. Make `FetchAsync` throw before its `await` when `ms < 0`. Call it without awaiting and
   print `task.Status`. Where did the exception go — the call site or the Task?
2. Add `Console.WriteLine` after the `await` inside `FetchAsync` and print the thread. Run it
   10 times. Is it the same thread each time?
3. Rewrite the concurrent block using `Task.WhenAll`. What does `WhenAll` add over two
   sequential awaits of already-started tasks? (Hint: think about failures.)

## Deep Dive

The fast path in step 2 is a large part of why async .NET performs well. `Stream.ReadAsync`
on a buffered stream, a `Channel` read with items queued, a cache hit — all complete
synchronously, so `IsCompleted` is true and the `await` costs a branch. No state machine box,
no continuation, no thread hop. Code written as fully async is not paying async costs on the
paths where the answer is already available.

Challenge 1 exposes an important asymmetry. In an `async` method, an exception thrown
*anywhere* — including before the first `await` — is captured and placed on the returned
Task rather than thrown at the call site. So this does not do what it looks like:

```csharp
public async Task<User> GetAsync(string id)
{
    if (id is null) throw new ArgumentNullException(nameof(id));   // deferred!
    return await _db.FindAsync(id);
}
```

The caller sees the `ArgumentNullException` only when it awaits, possibly far away, possibly
never. If you want eager validation, split it: a synchronous outer method that validates and
then calls a private `async` one.

## Common Mistakes

- **Awaiting each call in a loop when the calls are independent.** N × latency instead of 1×.
- **Believing `await` starts the task.** It was started when the method was called.
- **`async` methods with no `await`.** The compiler warns; you built a state machine for
  nothing.
- **Expecting argument-validation exceptions at the call site.** They land on the Task.
