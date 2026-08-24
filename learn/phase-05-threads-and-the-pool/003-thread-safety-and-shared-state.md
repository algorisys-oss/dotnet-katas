---
id: "phase-05/003-thread-safety-and-shared-state"
title: "What 'Thread-Safe' Actually Claims"
phase: 5
sequence: 3
difficulty: "intermediate"
tags: ["thread-safety", "shared-state", "immutability"]
prerequisites: ["phase-05/002-the-thread-pool"]
estimated_minutes: 12
---

## Concept

"Thread-safe" is not a property a type either has or lacks. It is a claim about **which
operations** are safe under **which concurrent access**, and the useful version is always
specific:

- **Immutable** — no writes exist, so no coordination is needed. `string`, `record` with
  init-only members, `ImmutableList<T>`.
- **Thread-safe for concurrent reads** — safe if *nobody* writes. This is `List<T>`,
  `Dictionary<K,V>`, and most of the BCL. One concurrent writer breaks it.
- **Thread-safe for individual operations** — each call is atomic, but a *sequence* of calls
  is not. `ConcurrentDictionary` is here: `TryGetValue` then `Add` is a race even though each
  half is safe.
- **Thread-affine** — must only be touched from one specific thread. UI controls.

The middle two are where bugs live. A `Dictionary<K,V>` written from two threads does not
merely lose an entry; a resize interleaved with an insert can corrupt the bucket chain and
send a later `TryGetValue` into an **infinite loop** — a hung thread at 100% CPU with no
exception anywhere.

## Key Insight

> "Thread-safe" without "for what operations, under what concurrency" is not a specification.
> Atomic operations do not compose into atomic sequences.

## Experiment

```csharp
// 1. Unsynchronised Dictionary writes: lost entries, or worse.
var dict = new Dictionary<int, int>();
try
{
    Parallel.For(0, 10_000, i => dict[i] = i);        // DO NOT DO THIS
    Console.WriteLine($"dictionary count: {dict.Count} (expected 10000)");
}
catch (Exception ex)
{
    Console.WriteLine($"dictionary threw: {ex.GetType().Name}");
}

// 2. ConcurrentDictionary: each operation atomic, count correct.
var safe = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
Parallel.For(0, 10_000, i => safe[i] = i);
Console.WriteLine($"concurrent count: {safe.Count}");

// 3. ...but a SEQUENCE of atomic operations is still a race.
var counts = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
Parallel.For(0, 10_000, _ =>
{
    counts.TryGetValue("hits", out var current);      // atomic
    counts["hits"] = current + 1;                     // atomic — but not together
});
Console.WriteLine($"read-then-write : {counts["hits"]} (expected 10000)");

// 4. The composed operation, done atomically.
var atomic = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
Parallel.For(0, 10_000, _ => atomic.AddOrUpdate("hits", 1, (_, v) => v + 1));
Console.WriteLine($"AddOrUpdate     : {atomic["hits"]}");
```

## Expected Output

```
dictionary threw: AggregateException
concurrent count: 10000
read-then-write : 2912 (expected 10000)
AddOrUpdate     : 10000
```

Your numbers will differ; the first and third lines will be wrong, and *how* wrong varies
run to run. Line 1 may instead hang or throw — all three outcomes are possible from the same
code, which is what makes it so dangerous.

## Challenge

1. Run the first case twenty times. Record the distribution of results: correct, wrong count,
   exception, hang. That variability is the actual hazard.
2. `AddOrUpdate`'s update delegate can be invoked **more than once** under contention.
   Prove it by counting invocations. Why is that acceptable, and what must the delegate
   therefore never do?
3. Replace case 3 with `Interlocked.Increment(ref _field)` on a plain `int` field. Compare
   throughput against `AddOrUpdate`. Explain the gap.

## Deep Dive

`ConcurrentDictionary` is lock-free on reads and uses **striped locking** on writes — the
bucket array is divided into regions, each with its own lock, so writers to different
regions do not contend. That design has consequences worth knowing: `Count` and
`ToArray()` take *all* the locks and are genuinely expensive, and `GetOrAdd`'s value factory
may run more than once for the same key (only one result wins). Never put a side effect in
that factory.

The general principle: **prefer designs where the question does not arise**. In descending
order of robustness —

1. **No shared mutable state.** Give each task its own data, combine at the end. This is why
   `Parallel.For` has thread-local overloads and why PLINQ aggregates the way it does.
2. **Immutable state.** Publish a new object; readers never see a half-written one.
3. **Atomic primitives.** `Interlocked` for counters and flags.
4. **A lock.** Correct, and the thing you reach for when the above do not fit.

Documentation convention in the BCL: static members of the framework types are thread-safe,
instance members are not, unless the docs explicitly say otherwise. That is the default
assumption to carry into your own types — and to state explicitly in your own XML docs.

## Common Mistakes

- **Sharing a `Dictionary`, `List`, or `HashSet` across threads with any writer.** Not
  merely lossy — potentially a corrupted internal structure and an infinite loop.
- **Assuming `ConcurrentDictionary` makes your logic atomic.** It makes each *call* atomic.
- **A side effect inside `GetOrAdd` / `AddOrUpdate` factories.** They can run more than once.
- **Calling `.Count` on a concurrent collection in a hot loop.** It takes every lock.
- **`static` mutable fields.** Every static is shared by every thread in the process, by
  construction.
