---
id: "phase-06/004-valuetask-and-allocation"
title: "ValueTask: The Task You Do Not Allocate"
phase: 6
sequence: 4
difficulty: "advanced"
tags: ["valuetask", "allocations", "performance", "async"]
prerequisites: ["phase-06/003-combinators-and-exceptions"]
estimated_minutes: 12
---

## Concept

Every `async Task<T>` that actually suspends allocates: the boxed state machine, and a
`Task<T>` to hand back. For a method that *usually completes synchronously* — a cache hit, a
buffered stream read, a value already in memory — that is an allocation per call for nothing.

`ValueTask<T>` is a struct with two fields: a `T` and an object. On the synchronous path it
holds the value directly and allocates nothing. Only when the operation genuinely has to
suspend does it wrap a `Task` or an `IValueTaskSource`.

The cost is a much stricter contract. A `ValueTask`:

- may be awaited **exactly once**;
- must not be awaited **concurrently**;
- must not have `.Result` read before it completes;
- must not be stored and re-used.

Violating any of these is undefined behaviour, not an exception — and with a pooled
`IValueTaskSource` backing it, you can read another operation's result. `Task` has none of
these restrictions because it is immutable once completed.

## Key Insight

> `ValueTask` trades safety for an allocation. Return it when the synchronous path dominates
> and you have measured; await it once, immediately, and never store it.

## Experiment

```csharp
var cache = new Dictionary<int, string> { [1] = "cached" };

async Task<string> AsTask(int id)
{
    if (cache.TryGetValue(id, out var hit)) return hit;      // still allocates a Task
    await Task.Delay(1);
    return "fetched";
}

async ValueTask<string> AsValueTask(int id)
{
    if (cache.TryGetValue(id, out var hit)) return hit;      // allocates nothing
    await Task.Delay(1);
    return "fetched";
}

var before = GC.GetTotalAllocatedBytes(precise: true);
for (var i = 0; i < 100_000; i++) await AsTask(1);
Console.WriteLine($"Task<string>      : {GC.GetTotalAllocatedBytes(precise: true) - before,10:N0} bytes");

before = GC.GetTotalAllocatedBytes(precise: true);
for (var i = 0; i < 100_000; i++) await AsValueTask(1);
Console.WriteLine($"ValueTask<string> : {GC.GetTotalAllocatedBytes(precise: true) - before,10:N0} bytes");

// The asynchronous path allocates for both.
before = GC.GetTotalAllocatedBytes(precise: true);
for (var i = 0; i < 10_000; i++) await AsValueTask(999);
Console.WriteLine($"ValueTask (async) : {GC.GetTotalAllocatedBytes(precise: true) - before,10:N0} bytes");

// Awaiting twice is a contract violation. AsTask() is the escape hatch.
var vt = AsValueTask(1);
var asTask = vt.AsTask();                 // convert ONCE, then reuse freely
Console.WriteLine($"{await asTask} / {await asTask}");
```

## Expected Output

```
Task<string>      :  7,201,976 bytes
ValueTask<string> :         72 bytes
ValueTask (async) :  2,818,176 bytes
cached / cached
```

Seventy-two bytes across a hundred thousand calls — a one-off, not per call. The `Task`
version allocated **seven megabytes** for the same work: a `Task<string>` per call, every
call, to carry a value it already had. On the asynchronous path `ValueTask` allocates as much
as `Task` did, sometimes marginally more because it wraps. The win is entirely in the
already-have-the-answer case.

## Challenge

1. `await` the same `ValueTask` twice directly (no `AsTask`). It may work, throw, or return
   garbage depending on the backing source. Explain why "it worked in my test" proves nothing.
2. Add `[MethodImpl(MethodImplOptions.AggressiveInlining)]` and split the method into a
   synchronous fast path plus a private `async ValueTask<T> Slow(...)`. Measure again — why
   is that shape faster than one `async` method?
3. Find `Stream.ReadAsync`, `Channel<T>.Reader.ReadAsync`, and `IAsyncEnumerator.MoveNextAsync`
   in the BCL. All three return `ValueTask`. What do they have in common?

## Deep Dive

The **split fast path** in challenge 2 is the pattern the BCL actually uses:

```csharp
public ValueTask<string> GetAsync(int id) =>
    Cache.TryGetValue(id, out var hit)
        ? new ValueTask<string>(hit)          // no state machine at all
        : new ValueTask<string>(SlowAsync(id));

private async Task<string> SlowAsync(int id) { ... }
```

Marking the outer method `async` forces the compiler to build a state machine for it even
when it returns immediately. Keeping the outer method synchronous means the fast path
executes no async machinery whatsoever — the difference between "allocates nothing" and
"allocates nothing but still runs a state machine".

`IValueTaskSource<T>` is the tier below. It lets a single object serve many sequential
operations by handing out `ValueTask`s backed by itself with a version token that
invalidates the previous one. `Socket`, `Channel`, and `PipeReader` all do this — it is how
a high-throughput server performs millions of async reads with zero steady-state allocation.
It is also exactly why awaiting a `ValueTask` twice can return *another operation's* result.

Guidance, unchanged since it was introduced: **`Task` by default.** Reach for `ValueTask`
in a hot, measured path where the synchronous case dominates. In a public API it pushes the
single-await constraint onto every caller, which is a real cost in a shared library.

## Common Mistakes

- **Returning `ValueTask` everywhere "because it is faster".** On the async path it is not,
  and you have handed every caller a footgun.
- **Storing a `ValueTask` in a field or a list.** Convert with `.AsTask()` first.
- **`Task.WhenAll` over `ValueTask`s.** There is no overload; you must `.AsTask()` each one,
  which allocates exactly what you were avoiding.
- **`.Result` on an incomplete `ValueTask`.** With `Task` that blocks; with `ValueTask` it is
  undefined behaviour.
