---
id: "phase-09/003-plinq"
title: "PLINQ: One Method Call from Serial to Parallel"
phase: 9
sequence: 3
difficulty: "intermediate"
tags: ["plinq", "linq", "parallel", "aggregation"]
prerequisites: ["phase-09/002-partitioning"]
estimated_minutes: 13
---

## Concept

`.AsParallel()` turns a LINQ query into a parallel one. The operators are the same; the
execution engine partitions the source, runs the pipeline per partition, and merges the
results.

That merge is where the interesting behaviour lives:

- **By default the result order is *undefined*, not scrambled.** Partitions finish when they
  finish. In practice a simple pipeline over an array often comes back in input order anyway,
  because range partitioning hands out contiguous blocks and the merge concatenates them in
  partition order. That accidental ordering is exactly the trap: your test passes, and a
  change in source, operator, or core count breaks it. `.AsOrdered()` is the only guarantee —
  at the cost of buffering, and often most of the speedup.
- **`.WithDegreeOfParallelism(n)`** caps worker count.
- **`.WithMergeOptions(ParallelMergeOptions.NotBuffered)`** streams results out as they are
  produced instead of collecting them.
- **`.AsSequential()`** ends the parallel region, so later operators run serially.

PLINQ is genuinely worth it when the per-element work is substantial and independent. For
`Where`/`Select` over cheap predicates it is reliably *slower* than plain LINQ — partitioning
and merging cost more than the work.

## Key Insight

> `AsParallel()` is one method call and the query means something different afterwards: order
> is no longer *guaranteed* (even when it happens to hold), exceptions arrive wrapped in an
> `AggregateException`, and your delegates now run concurrently.

## Experiment

```csharp
using System.Diagnostics;

var data = Enumerable.Range(1, 2_000_000).ToArray();
static bool Expensive(int n) { for (var i = 2; i * i <= n; i++) if (n % i == 0) return false; return n > 1; }

var sw = Stopwatch.StartNew();
var serial = data.Where(Expensive).Count();
Console.WriteLine($"LINQ                 : {sw.ElapsedMilliseconds,5} ms  {serial:N0} primes");

sw.Restart();
var parallel = data.AsParallel().Where(Expensive).Count();
Console.WriteLine($"PLINQ                : {sw.ElapsedMilliseconds,5} ms  {parallel:N0} primes");

sw.Restart();
var ordered = data.AsParallel().AsOrdered().Where(Expensive).Take(10).ToArray();
Console.WriteLine($"PLINQ AsOrdered      : {sw.ElapsedMilliseconds,5} ms  first: {string.Join(",", ordered)}");

// Execution order is NOT input order — ForAll bypasses the merge and shows it.
var seen = new System.Collections.Concurrent.ConcurrentQueue<int>();
Enumerable.Range(0, 16).AsParallel()
    .Select(n => { Thread.Sleep((16 - n) * 25); return n; })
    .ForAll(seen.Enqueue);
Console.WriteLine($"ForAll (completion)  : {string.Join(",", seen)}");

var merged = Enumerable.Range(0, 16).AsParallel()
    .Select(n => { Thread.Sleep((16 - n) * 25); return n; })
    .ToArray();
Console.WriteLine($"ToArray (merged)     : {string.Join(",", merged)}");

// Cheap predicate: PLINQ's setup cost is never repaid, at any size.
Console.WriteLine();
foreach (var size in new[] { 1_000, 10_000, 100_000, 1_000_000 })
{
    var src = Enumerable.Range(1, size).ToArray();
    src.Where(n => n % 3 == 0).Count();
    src.AsParallel().Where(n => n % 3 == 0).Count();          // warm up both paths
    sw.Restart();
    for (var r = 0; r < 200; r++) src.Where(n => n % 3 == 0).Count();
    var perLinq = sw.Elapsed.TotalMilliseconds / 200;
    sw.Restart();
    for (var r = 0; r < 200; r++) src.AsParallel().Where(n => n % 3 == 0).Count();
    var perPlinq = sw.Elapsed.TotalMilliseconds / 200;
    Console.WriteLine($"n={size,9:N0}  LINQ {perLinq,7:F3} ms   PLINQ {perPlinq,7:F3} ms   " +
                      $"{(perPlinq < perLinq ? "PLINQ wins" : "PLINQ LOSES")}");
}

// Exceptions arrive aggregated.
try { _ = data.AsParallel().Select(n => n == 500_000 ? throw new InvalidOperationException("boom") : n).ToArray(); }
catch (AggregateException ex) { Console.WriteLine($"\ncaught {ex.InnerExceptions.Count} inner: {ex.InnerException!.Message}"); }
```

## Expected Output

```
LINQ                 :   590 ms  148,933 primes
PLINQ                :   178 ms  148,933 primes
PLINQ AsOrdered      :    13 ms  first: 2,3,5,7,11,13,17,19,23,29
ForAll (completion)  : 15,14,13,12,11,10,9,8,6,4,2,0,7,5,3,1
ToArray (merged)     : 0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15

n=    1,000  LINQ   0.068 ms   PLINQ   0.294 ms   PLINQ LOSES
n=   10,000  LINQ   0.110 ms   PLINQ   1.134 ms   PLINQ LOSES
n=  100,000  LINQ   0.629 ms   PLINQ   0.869 ms   PLINQ LOSES
n=1,000,000  LINQ   1.154 ms   PLINQ   1.875 ms   PLINQ LOSES

caught 1 inner: boom
```

Three separate lessons in one run.

**PLINQ wins on the expensive predicate** — several times faster, bounded by core count.

**PLINQ loses on the cheap one at every size tested.** Partitioning and merging cost more
than `n % 3`, and no amount of data repays that. The crossover is about work *per element*,
not element count.

**`ForAll` and `ToArray` disagree about order.** `ForAll` bypasses the merge, so it reports
genuine completion order — reversed here, because the later items sleep less. `ToArray` runs
the same query and comes back in input order, because range partitioning hands out contiguous
blocks and the merge concatenates them in partition order. That coincidence is precisely the
trap: nothing guarantees it, and a change of source, operator, or core count can take it
away. If you need order, say `AsOrdered()`.

## Challenge

1. Add `.WithDegreeOfParallelism(2)` and re-measure the expensive case. Is the speedup
   proportional to the degree? Where does it stop scaling?
2. Use `.ForAll(x => Console.WriteLine(x))` instead of `foreach`. It skips the merge entirely
   — measure the difference, and explain what you gave up.
3. Write a PLINQ query with `Aggregate` using the four-argument overload (seed, accumulator,
   combiner, selector). Explain why the two-argument version is wrong in parallel.

## Deep Dive

**`Aggregate` in PLINQ is the trap that produces wrong answers rather than slow ones.** The
simple `Aggregate(seed, func)` overload assumes a single accumulator threaded through every
element. In parallel there are several accumulators, one per partition, and PLINQ needs to
know how to combine them. The four-argument overload —
`Aggregate(seed, accumulator, combiner, resultSelector)` — supplies that. Use the wrong one
and PLINQ either throws or silently gives a result that depends on partition count.

For the same reason your delegates must be **pure**: no shared mutable state, no order
dependence, no side effects that assume sequential execution. `Select(x => { _list.Add(x); return x; })`
is a corruption waiting to happen.

**`AsOrdered` is not always expensive** — note that it was *faster* in the experiment above,
because `Take(10)` on an ordered query lets PLINQ stop early once the first ten in-order
elements are known. Combined with `Take`/`First`, ordering can help. Combined with a full
`ToArray()` over millions of elements, it costs most of the parallelism.

**PLINQ versus `Parallel.ForEach`**: PLINQ is for *queries* that produce a result sequence,
with composable operators and built-in aggregation. `Parallel.ForEach` is for *actions* over
a collection, with finer control over partitioning and early exit. When you find yourself
writing `.AsParallel().ForAll(...)`, you wanted `Parallel.ForEach`.

## Common Mistakes

- **`AsParallel()` on cheap operations.** Slower, reliably.
- **The two-argument `Aggregate` in parallel.** Wrong results, not an exception.
- **Assuming order is preserved.** It is not, unless you ask.
- **Side effects in query delegates.** They run concurrently on partitions.
- **Catching a bare exception from PLINQ.** It arrives as an `AggregateException`.
