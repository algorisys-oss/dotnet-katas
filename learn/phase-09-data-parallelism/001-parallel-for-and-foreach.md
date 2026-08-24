---
id: "phase-09/001-parallel-for-and-foreach"
title: "Parallel.For, and the Aggregation Trap"
phase: 9
sequence: 1
difficulty: "intermediate"
tags: ["parallel", "tpl", "cpu-bound", "aggregation"]
prerequisites: ["phase-08/001-atomicity-and-interlocked"]
estimated_minutes: 14
---

## Concept

`Parallel.For` and `Parallel.ForEach` split a range or a sequence across pool threads, run
your delegate on each piece, and return when all of them finish. They are **blocking** and
**CPU-oriented**: the calling thread participates in the work and does not return until
everything is done.

Three things decide whether you get a speedup:

- **Work per item.** The per-item overhead is real — a delegate invocation, partition
  bookkeeping, occasional synchronisation. Below roughly a microsecond of work per item, that
  overhead dominates and the parallel version loses.
- **Shared state.** If every iteration touches a shared variable, you have serialised the
  loop and added contention on top.
- **Item cost variance.** Range partitioning is decided up front (next kata).

The aggregation overload exists precisely for the second point. It gives each partition a
**thread-local accumulator** and combines them once at the end, so the shared variable is
touched a handful of times instead of a million.

## Key Insight

> `Parallel.For` scales exactly as far as the work is independent. One shared counter in the
> body converts a parallel loop into a serial one with extra overhead.

## Experiment

```csharp
using System.Diagnostics;

var data = Enumerable.Range(1, 2_000_000).ToArray();
static double Heavy(int x)
{
    double a = 0;
    for (var k = 0; k < 15; k++) a += Math.Sqrt(x + k) * Math.Log(x + k + 1);
    return a;
}
Heavy(1);                                        // warm up the JIT

var sw = Stopwatch.StartNew();
double serial = 0;
foreach (var x in data) serial += Heavy(x);
Console.WriteLine($"serial                  : {sw.ElapsedMilliseconds,5} ms  sum={serial:F0}");

// WRONG: shared accumulator, guarded — correct but serialised.
sw.Restart();
double shared = 0;
var gate = new object();
Parallel.ForEach(data, x => { var v = Heavy(x); lock (gate) shared += v; });
Console.WriteLine($"parallel + lock         : {sw.ElapsedMilliseconds,5} ms  sum={shared:F0}");

// RIGHT: thread-local accumulator, combined once per partition.
sw.Restart();
double aggregated = 0;
Parallel.ForEach(
    data,
    () => 0.0,                                   // per-partition seed
    (x, _, local) => local + Heavy(x),           // body: touches only the local
    local => { lock (gate) aggregated += local; } // combine: runs once per partition
);
Console.WriteLine($"parallel + thread-local : {sw.ElapsedMilliseconds,5} ms  sum={aggregated:F0}");

// Too little work per item — parallel loses.
sw.Restart();
var trivial = 0L;
foreach (var x in data) trivial += x;
Console.WriteLine($"\ntrivial serial          : {sw.ElapsedMilliseconds,5} ms");

sw.Restart();
long trivialPar = 0;
Parallel.ForEach(data, () => 0L, (x, _, local) => local + x,
    local => Interlocked.Add(ref trivialPar, local));
Console.WriteLine($"trivial parallel        : {sw.ElapsedMilliseconds,5} ms");

Console.WriteLine($"\ncores: {Environment.ProcessorCount}");
```

## Expected Output

```
serial                  :   291 ms  sum=391512980360
parallel + lock         :  1319 ms  sum=391512980360
parallel + thread-local :    68 ms  sum=391512980360

trivial serial          :     0 ms
trivial parallel        :    16 ms

cores: 12
```

The locked version is **five times slower than plain serial code** — every one of two
million iterations contends for the same lock, so twelve cores spend their time queueing.
The thread-local version, doing identical work, is around 20× faster than the locked one and
several times faster than serial. And the trivial loop is slower in parallel, because
`local + x` is cheaper than the machinery wrapped around it.

## Challenge

1. Replace the `lock` in the combine step with `Interlocked.Add` on a `long`. How many times
   does the combine delegate actually run? (Hint: it is per *partition*, not per item.)
2. Add `new ParallelOptions { MaxDegreeOfParallelism = n }` and chart wall time for n = 1..16.
   Where is the knee relative to `Environment.ProcessorCount`?
3. Throw from inside the body for one item. What exception type reaches the caller, and how
   many iterations still ran after the throw?

## Deep Dive

**`ParallelLoopState` gives you early exit**, and the two methods differ in a way that
matters. `state.Break()` means "stop, but finish every iteration with an index lower than
this one" — it preserves sequential semantics, so the result matches what a serial loop would
have produced. `state.Stop()` means "stop as soon as possible", which is faster but gives no
guarantee about which iterations ran. Use `Break` for "find the first match", `Stop` for "any
match will do".

**Exceptions** from the body are collected and thrown as an `AggregateException` after the
loop finishes — the loop does not abandon in-flight partitions. So a throw does not stop the
other seven cores immediately; expect more iterations to have run than you would guess.

**`Parallel.ForEachAsync`** (.NET 6+) is the async-shaped sibling, and it is the right answer
for I/O: it takes an `async` body, honours `MaxDegreeOfParallelism` as a genuine concurrency
limit, and never blocks a thread on a wait. Using `Parallel.ForEach` for I/O gives you one
blocked pool thread per item, which is the anti-pattern from phase 05.

**When not to parallelise at all**: the body allocates heavily (you have moved the bottleneck
to the GC), the body is I/O (use async), the collection is small, or the per-item work is
under a microsecond. Measure. The `Heavy` versus `trivial` pair above is the whole lesson.

## Common Mistakes

- **A `lock` inside the loop body.** You have written a serial loop that also pays for threads.
- **Ignoring the aggregation overloads.** They exist for the most common shape there is.
- **`Parallel.ForEach` over async work.** One blocked thread per item.
- **Assuming order.** Partitions complete in arbitrary order; `Parallel.For` guarantees
  nothing about execution sequence.
- **Parallelising trivial bodies.** The overhead is larger than the work.
