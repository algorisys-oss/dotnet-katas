---
id: "phase-11/001-measuring-properly"
title: "Measuring Instead of Guessing"
phase: 11
sequence: 1
difficulty: "intermediate"
tags: ["benchmarking", "benchmarkdotnet", "performance", "measurement"]
prerequisites: ["phase-00/001-from-csharp-to-machine-code"]
estimated_minutes: 12
---

## Concept

A `Stopwatch` around a loop is wrong in at least five ways, and all five push in the same
direction — they make whichever version you wrote second look better.

- **JIT warmup.** The first call compiles at tier 0; hot methods are recompiled at tier 1
  after ~30 calls. Timing from cold measures the compiler.
- **Dead-code elimination.** If you never use the result, the JIT is entitled to delete the
  work entirely.
- **GC timing.** A collection triggered by the previous benchmark lands in this one.
- **Variance.** One run tells you nothing about the distribution; CPU frequency scaling alone
  can move a result 30%.
- **Debug builds.** Inlining disabled, locals kept alive. Any conclusion is void.

BenchmarkDotNet handles every one: it generates a project per benchmark, runs pilot
iterations to pick an iteration count, warms up until the JIT stabilises, isolates GC
between runs, consumes results so they cannot be optimised away, and reports mean, error, and
standard deviation.

## Key Insight

> A number without a distribution is not a measurement. If you cannot state the variance and
> the machine, you have not measured anything.

## Experiment

```csharp
using System.Diagnostics;

// A naive benchmark, run twice in different orders.
static long Time(Action a, int n) { var sw = Stopwatch.StartNew(); for (var i = 0; i < n; i++) a(); return sw.ElapsedMilliseconds; }

static string Concat(int n)      { var s = ""; for (var i = 0; i < n; i++) s += i; return s; }
static string Builder(int n)     { var b = new System.Text.StringBuilder(); for (var i = 0; i < n; i++) b.Append(i); return b.ToString(); }

Console.WriteLine("--- cold, concat first ---");
Console.WriteLine($"concat : {Time(() => Concat(1000), 100)} ms");
Console.WriteLine($"builder: {Time(() => Builder(1000), 100)} ms");

Console.WriteLine("--- same process, builder first ---");
Console.WriteLine($"builder: {Time(() => Builder(1000), 100)} ms");
Console.WriteLine($"concat : {Time(() => Concat(1000), 100)} ms");

// Dead-code elimination: the result is never used.
Console.WriteLine("\n--- result discarded ---");
var sw2 = Stopwatch.StartNew();
for (var i = 0; i < 10_000_000; i++) { var x = Math.Sqrt(i); }
Console.WriteLine($"discarded : {sw2.ElapsedMilliseconds} ms");

double sink = 0;
sw2.Restart();
for (var i = 0; i < 10_000_000; i++) sink += Math.Sqrt(i);
Console.WriteLine($"consumed  : {sw2.ElapsedMilliseconds} ms   (sink={sink:F0})");

Console.WriteLine($"\nbuild configuration: {(IsDebug() ? "DEBUG — measurements are meaningless" : "RELEASE")}");
static bool IsDebug()
{
#if DEBUG
    return true;
#else
    return false;
#endif
}
```

## Expected Output

```
--- cold, concat first ---
concat : 34 ms
builder: 9 ms
--- same process, builder first ---
builder: 1 ms
concat : 23 ms

--- result discarded ---
discarded : 9 ms
consumed  : 29 ms   (sink=21081849486)

build configuration: RELEASE
```

`Builder` measured several times slower cold than warm — a difference from JIT alone that is
larger than many of the gaps people optimise for, and it lands on whichever version you time
first. And the discarded loop was **several times faster** than the consumed one, because
most of it did not happen: with the result unused, the JIT is free to delete the work.

## Challenge

1. Install BenchmarkDotNet, convert this into `[Benchmark]` methods with `[MemoryDiagnoser]`,
   and compare its reported means to the numbers above. Note the error bars.
2. Add `[Params(10, 100, 1000, 10000)]` for the length. At what N does `+=` stop being
   acceptable? (The answer is smaller than most people guess.)
3. Run the same benchmark on battery and on mains power. Explain the difference in terms of
   CPU frequency scaling, and why that alone justifies reporting variance.

## Deep Dive

**Micro-benchmarks answer micro-questions.** `StringBuilder` beating `+=` by 40× in a loop
does not mean your API got faster — if string concatenation is 0.1% of request time, you have
improved nothing measurable. The order of operations is always: profile the whole system,
find where the time actually is, *then* micro-benchmark the candidate fix.

**Profilers for the whole-system step**: `dotnet-trace` collects CPU samples in production
with low overhead; `dotnet-counters` gives you live runtime counters (GC, thread pool,
exceptions, lock contention); `dotnet-dump` plus `dotnet-gcdump` capture a hang or a leak.
All three are cross-platform, free, and installable with `dotnet tool install -g`.

**The counters that matter most**, and what a bad value means:

- `threadpool-queue-length` climbing while `cpu-usage` is low → starvation (phase 05).
- `gen-2-gc-count` climbing steadily → something is surviving that should not (phase 04).
- `monitor-lock-contention-count` high → a hot lock; shrink the critical section (phase 08).
- `exception-count` high in steady state → exceptions used for control flow, which is
  expensive.

**Reporting.** State the machine, core count, RID, .NET version, build configuration, input
size, iteration count, and the variance. A speedup claim without those cannot be reproduced,
and an unreproducible speedup is indistinguishable from noise.

## Common Mistakes

- **Benchmarking in Debug.** Every conclusion is invalid.
- **One run, one number.** No variance, no confidence.
- **Discarding the result.** The JIT deletes the work.
- **Not warming up.** You measured the JIT.
- **Micro-optimising before profiling.** Fast code in the wrong place is still slow software.
