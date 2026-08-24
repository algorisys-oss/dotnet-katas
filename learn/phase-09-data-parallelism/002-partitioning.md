---
id: "phase-09/002-partitioning"
title: "Partitioning: Who Decides Which Thread Gets Which Item"
phase: 9
sequence: 2
difficulty: "advanced"
tags: [partitioning, parallel, load-balancing, work-stealing]
prerequisites: ["phase-09/001-parallel-for-and-foreach"]
estimated_minutes: 13
---

## Concept

Before a parallel loop runs a single item, something must decide **which thread gets which
items**. That decision is made with no knowledge of what any item costs.

- **Static range partitioning** — split the range into one contiguous block per worker, up
  front, and never revisit it. Cheap, allocation-free, and cache-friendly: each worker walks
  memory sequentially.
- **Chunk partitioning** — workers take small chunks and come back for more. Balances well,
  but needs synchronisation on a shared enumerator.

Static ranges have an obvious failure mode: wall time is set by the **slowest partition**, so
if the last tenth of your data is forty times more expensive, eleven cores finish early and
sit idle while one grinds.

The TPL knows this, which is why `Parallel.For`/`ForEach` do **not** use a plain static
split. They use a **replicating range partitioner with work stealing**: a worker that runs
dry takes the *tail* of a busy worker's range. That is why the default usually copes with
skew — and why you can destroy your own speedup by replacing it with a fixed
`Partitioner.Create(from, to, rangeSize)`.

## Key Insight

> Speedup is set by the slowest partition, not the average. The default partitioner steals
> work to keep partitions even; a hand-rolled static range cannot, and skewed data punishes
> it immediately.

:::visual partitioning

## Experiment

```csharp
using System.Diagnostics;
using System.Collections.Concurrent;

static double Work(int units) { double a = 0; for (var i = 0; i < units * 20_000; i++) a += Math.Sqrt(i); return a; }
static int Cost(int i) => i < 3_600 ? 1 : 40;      // flat, then 40x for the last 10%
const int N = 4_000;
Work(1);                                            // warm up the JIT

var sw = Stopwatch.StartNew();
for (var i = 0; i < N; i++) Work(Cost(i));
var serial = sw.ElapsedMilliseconds;
Console.WriteLine($"serial                        : {serial,5} ms");

// Static ranges: the split is fixed up front and nobody can help the slow partition.
sw.Restart();
Parallel.ForEach(Partitioner.Create(0, N, N / Environment.ProcessorCount),
    range => { for (var i = range.Item1; i < range.Item2; i++) Work(Cost(i)); });
Console.WriteLine($"STATIC ranges (no stealing)   : {sw.ElapsedMilliseconds,5} ms  speedup {serial/(double)sw.ElapsedMilliseconds:F1}x");

// The default: a replicating range partitioner that steals from busy workers.
sw.Restart();
Parallel.For(0, N, i => Work(Cost(i)));
Console.WriteLine($"default (stealing) partitioner: {sw.ElapsedMilliseconds,5} ms  speedup {serial/(double)sw.ElapsedMilliseconds:F1}x");
Console.WriteLine($"cores: {Environment.ProcessorCount}");
```

## Expected Output

```
serial                        :  1078 ms
STATIC ranges (no stealing)   :   827 ms  speedup 1.3x
default (stealing) partitioner:   343 ms  speedup 3.1x
cores: 12
```

Same work, same machine, same item costs. The hand-partitioned version barely beat serial;
the default was several times faster. Eleven of the twelve static partitions finished almost
immediately and then had nothing to do, because their share of the range was decided before
anyone knew the last tenth was expensive.

(Absolute numbers depend on your core count and load; the gap between the two rows is the
point, and it reproduces.)

## Challenge

1. Change `Cost` to return `1` for every item. Both versions should now be close. That is the
   case where static partitioning is fine — and it is also the case people extrapolate from.
2. Shuffle the input before the static run (`skewed.OrderBy(_ => Random.Shared.Next())`).
   Randomising turns systematic skew into noise, which a static split handles well. Why is
   that a fragile fix in production?
3. Sort the items most-expensive-first and re-run the static version.
   Longest-processing-time-first is a classic scheduling heuristic — how close does it get?

## Deep Dive

`Partitioner.Create` is the knob when you genuinely need to override the default.
`EnumerablePartitionerOptions.NoBuffering` forces a chunk size of one — maximum balance,
maximum synchronisation. `Partitioner.Create(from, to, rangeSize)` gives you explicit ranges
and a body that takes a `(from, to)` tuple, which removes the per-item delegate call. That
last one is a genuine optimisation for uniform, very cheap items — and, as the experiment
shows, a genuine pessimisation for skewed ones. Reach for it only with a measurement.

**PLINQ partitions differently.** It uses static range partitioning for indexable sources and
does far less stealing, so skew hurts PLINQ noticeably more than `Parallel.ForEach`. If a
PLINQ query underperforms on uneven work, `Partitioner.Create(source, NoBuffering)` before
`AsParallel()` is the usual fix.

**False sharing** hides here too. If each worker writes to `results[i]` and the indices are
adjacent, several workers write into the same 64-byte cache line, and every write invalidates
that line in the other cores' caches. The symptom is a parallel loop that is *slower* than
serial with no lock anywhere. Fix it by accumulating into a thread-local and writing once —
the aggregation overload from the previous kata.

**Ordering.** `Parallel.ForEach` makes no promise about execution order. If you need results
in input order, index into a pre-sized array (`results[i] = f(items[i])` is safe, because each
index is written exactly once) rather than appending to a shared list.

## Common Mistakes

- **Replacing the default partitioner without measuring.** The default steals work; most
  hand-rolled static splits do not, and skewed data punishes them.
- **Assuming equal item counts means equal work.** They rarely are.
- **Reporting speedup from an average.** Wall time is the max over partitions.
- **Adjacent writes from different workers.** False sharing, and it looks like nothing.
