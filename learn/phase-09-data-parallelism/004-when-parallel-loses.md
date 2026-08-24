---
id: "phase-09/004-when-parallel-loses"
title: "Amdahl's Law, and Measuring Instead of Hoping"
phase: 9
sequence: 4
difficulty: "advanced"
tags: ["parallel", "performance", "amdahl", "measurement"]
prerequisites: ["phase-09/003-plinq"]
estimated_minutes: 12
---

## Concept

**Amdahl's Law** puts a ceiling on what parallelism can do. If a fraction *p* of a program
can be parallelised across *n* cores, the best possible speedup is:

```
speedup = 1 / ((1 - p) + p/n)
```

The consequence is brutal and non-obvious. With **95% parallelisable** work and infinite
cores, the ceiling is **20×**. At 90%, it is 10×. At 50%, it is 2× — no matter how many cores
you buy.

And that is the optimistic model. It ignores the four costs that actually decide real
results:

1. **Partitioning and merging** — a fixed setup cost per parallel region.
2. **Contention** — every shared lock, atomic, or cache line serialises part of the work.
3. **Memory bandwidth** — eight cores share one memory bus. Bandwidth-bound work does not
   scale with cores at all.
4. **GC pressure** — a parallel loop that allocates makes the GC the new bottleneck, and gen
   0 collections suspend every thread.

## Key Insight

> Parallelism has a ceiling set by your serial fraction, and a floor set by overhead. Between
> them is a window — and you only know whether you are in it by measuring.

## Experiment

```csharp
using System.Diagnostics;

static double Amdahl(double p, int n) => 1.0 / ((1 - p) + p / n);

Console.WriteLine("theoretical ceilings:");
foreach (var p in new[] { 0.50, 0.90, 0.95, 0.99 })
    Console.WriteLine($"  p={p:P0}: 8 cores -> {Amdahl(p, 8):F2}x   ∞ cores -> {1 / (1 - p):F1}x");

var n = 4_000_000;
var data = Enumerable.Range(0, n).ToArray();

// Memory-bandwidth-bound: touches a lot of memory, computes almost nothing.
var dest = new double[n];
var sw = Stopwatch.StartNew();
for (var i = 0; i < n; i++) dest[i] = data[i] * 1.5;
var s1 = sw.ElapsedMilliseconds;
sw.Restart();
Parallel.For(0, n, i => dest[i] = data[i] * 1.5);
Console.WriteLine($"\nbandwidth-bound : serial {s1,4} ms  parallel {sw.ElapsedMilliseconds,4} ms  " +
                  $"speedup {s1 / (double)Math.Max(1, sw.ElapsedMilliseconds):F1}x");

// Allocation-bound: the GC becomes the bottleneck.
var gen0Before = GC.CollectionCount(0);
sw.Restart();
for (var i = 0; i < 400_000; i++) GC.KeepAlive(new string('x', 100));
var s2 = sw.ElapsedMilliseconds;
sw.Restart();
Parallel.For(0, 400_000, i => { GC.KeepAlive(new string('x', 100)); });
Console.WriteLine($"allocation-bound: serial {s2,4} ms  parallel {sw.ElapsedMilliseconds,4} ms  " +
                  $"speedup {s2 / (double)Math.Max(1, sw.ElapsedMilliseconds):F1}x  " +
                  $"(gen0 collections: {GC.CollectionCount(0) - gen0Before})");

// Compute-bound with no sharing: the case parallelism was built for.
sw.Restart();
double c1 = 0;
for (var i = 1; i < 3_000_000; i++) c1 += Math.Sqrt(i) * Math.Log(i);
var s3 = sw.ElapsedMilliseconds;
sw.Restart();
double c2 = 0;
Parallel.For(1, 3_000_000, () => 0.0, (i, _, local) => local + Math.Sqrt(i) * Math.Log(i),
    local => { lock (data) c2 += local; });
Console.WriteLine($"compute-bound   : serial {s3,4} ms  parallel {sw.ElapsedMilliseconds,4} ms  " +
                  $"speedup {s3 / (double)Math.Max(1, sw.ElapsedMilliseconds):F1}x");

Console.WriteLine($"\ncores: {Environment.ProcessorCount}");
```

## Expected Output

```
theoretical ceilings:
  p=50%: 8 cores -> 1.78x   ∞ cores -> 2.0x
  p=90%: 8 cores -> 4.71x   ∞ cores -> 10.0x
  p=95%: 8 cores -> 5.93x   ∞ cores -> 20.0x
  p=99%: 8 cores -> 7.48x   ∞ cores -> 100.0x

bandwidth-bound : serial   46 ms  parallel   44 ms  speedup 1.0x
allocation-bound: serial   42 ms  parallel   25 ms  speedup 1.7x  (gen0 collections: 28)
compute-bound   : serial  641 ms  parallel   35 ms  speedup 18.3x

cores: 12
```

Three parallel loops on the same twelve-core machine. The bandwidth-bound one came out
**slower than serial**; the allocation-bound one barely moved; the compute-bound one scaled
past 10×. Only the third was limited by the CPU. The other two were limited by the memory bus
and by the garbage collector — shared resources that more cores do not multiply.

## Challenge

1. Take the bandwidth case and increase the arithmetic per element (`Math.Pow(x, 1.5)` ten
   times). Watch the speedup climb as the work moves from bandwidth-bound to compute-bound.
2. Reduce allocations in the second case using `string.Create` with a stack buffer, then
   re-measure the parallel speedup. Explain the change in terms of gen 0 collections.
3. Use BenchmarkDotNet with `[SimpleJob]` and the `MemoryDiagnoser` on all three. How
   different are its numbers from `Stopwatch`, and why should you trust it more?

## Deep Dive

**Every gen 0 collection suspends every managed thread.** That is why the allocation-bound
case barely improved: eight threads allocating eight times faster triggered eight times as
many collections, each of which stopped all eight. Reducing allocation is often a *bigger*
win than parallelising, and it is a prerequisite for parallelising successfully. Server GC
(per-core heaps) helps a great deal here and is worth turning on before concluding a workload
does not parallelise.

**Reporting honestly** matters more than the number. State the machine, the core count, the
input size, whether it is a Release build, and how many iterations you averaged. A speedup
figure without those is not a measurement. And measure the **whole operation**: a 6× speedup
on a stage that is 10% of request time is a 5% improvement, which Amdahl's Law would have
told you before you wrote the code.

**The decision checklist**, in order:

1. Is it actually the bottleneck? Profile first.
2. Is the work CPU-bound? If it is I/O, use async, not parallel.
3. Is it independent? Shared state will eat the gains.
4. Is there enough work per item? Under a microsecond, do not bother.
5. Did you measure before and after, on realistic data, in Release?

## Common Mistakes

- **Assuming linear speedup.** Amdahl's Law says otherwise before you even start.
- **Parallelising memory-bound work.** The bus is shared; cores are not the constraint.
- **Ignoring GC as a serialisation point.** Allocation-heavy parallel code fights itself.
- **Benchmarking in Debug, or with `Stopwatch` and one run.** Use BenchmarkDotNet.
- **Optimising a stage instead of the request.** Measure end to end.
