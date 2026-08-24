---
id: "phase-08/001-atomicity-and-interlocked"
title: "Why count++ Loses Increments"
phase: 8
sequence: 1
difficulty: "intermediate"
tags: ["atomicity", "interlocked", "race-condition"]
prerequisites: ["phase-05/003-thread-safety-and-shared-state"]
estimated_minutes: 13
---

## Concept

`count++` is one C# operator and three machine operations: **read** the field, **add** one in
a register, **write** it back. A thread can be pre-empted between any two of them.

If two threads read the same value before either writes, both compute the same result and
one write silently overwrites the other. Two increments, one survivor. No exception, no
crash, just a number that is wrong by an amount that varies with load.

**Atomic** means indivisible: no other thread can observe an intermediate state. The CLR
guarantees that reads and writes of types up to the native word size (`int`, `bool`,
`float`, references — and `long`/`double` on 64-bit) are atomic *individually*. It guarantees
nothing about combining them.

`Interlocked` provides genuinely atomic read-modify-write operations, implemented as a single
CPU instruction with a `lock` prefix: `Increment`, `Decrement`, `Add`, `Exchange`,
`CompareExchange`.

## Key Insight

> Individual reads and writes are atomic. `x++`, `x += n`, and `if (x == null) x = new()` are
> not — they are two or three operations with a window in between.

:::visual race-condition

## Experiment

```csharp
using System.Diagnostics;

const int Threads = 8, PerThread = 200_000;

var plain = 0;
var sw1 = Stopwatch.StartNew();
Parallel.For(0, Threads, _ => { for (var i = 0; i < PerThread; i++) plain++; });
Console.WriteLine($"plain ++     : {plain,10:N0}  (expected {Threads * PerThread:N0})  {sw1.ElapsedMilliseconds,5} ms");

var atomic = 0;
sw1.Restart();
Parallel.For(0, Threads, _ => { for (var i = 0; i < PerThread; i++) Interlocked.Increment(ref atomic); });
Console.WriteLine($"Interlocked  : {atomic,10:N0}  {sw1.ElapsedMilliseconds,5} ms");

var locked = 0;
var gate = new object();
sw1.Restart();
Parallel.For(0, Threads, _ => { for (var i = 0; i < PerThread; i++) lock (gate) locked++; });
Console.WriteLine($"lock         : {locked,10:N0}  {sw1.ElapsedMilliseconds,5} ms");

long partitioned = 0;
sw1.Restart();
Parallel.For(0, Threads, () => 0L,
    (_, _, local) => { for (var i = 0; i < PerThread; i++) local++; return local; },
    local => Interlocked.Add(ref partitioned, local));
Console.WriteLine($"thread-local : {partitioned,10:N0}  {sw1.ElapsedMilliseconds,5} ms");

// CompareExchange: the primitive everything else is built on.
var value = 10;
var previous = Interlocked.CompareExchange(ref value, 99, comparand: 10);
Console.WriteLine($"CAS: previous={previous}, now={value}");
```

## Expected Output

```
plain ++     :    584,030  (expected 1,600,000)     38 ms
Interlocked  :  1,600,000     75 ms
lock         :  1,600,000    408 ms
thread-local :  1,600,000      4 ms
CAS: previous=10, now=99
```

Look at the numbers together. `plain++` lost roughly **half** its increments — and it was
among the fastest, which is exactly why the bug survives casual benchmarking. `Interlocked`
is correct at a few times the cost; `lock` is correct at several times that again. And
**partitioning into thread-locals and combining once is both correct and the fastest of
all** — by an order of magnitude — because it removes the sharing instead of synchronising
it. Your exact multipliers will differ; the ordering will not.

## Challenge

1. Run the `plain++` case ten times and record the results. Then run it with
   `MaxDegreeOfParallelism = 1`. Correct every time — explain why single-threaded testing
   cannot find this class of bug.
2. Implement a lock-free `Max` with `CompareExchange` in a retry loop:
   read, compute, CAS, retry on failure. Prove it under contention.
3. Put the counter in its own class padded to 128 bytes and re-measure `Interlocked`. Explain
   the improvement in terms of cache lines.

## Deep Dive

`Interlocked.CompareExchange(ref location, newValue, comparand)` is the universal primitive:
"if `location` still equals `comparand`, set it to `newValue`; return whatever was there."
Every lock-free algorithm is a loop around it —

```csharp
int current, updated;
do { current = _value; updated = Transform(current); }
while (Interlocked.CompareExchange(ref _value, updated, current) != current);
```

That loop is also the whole of `ConcurrentDictionary`'s and `ImmutableList`'s update paths.

**False sharing** (challenge 3) is the counter-intuitive part. Two `int` fields on different
threads with no logical relationship will destroy each other's performance if they land in
the same 64-byte cache line, because every write invalidates the line in the other core's
cache. Padding or `[StructLayout(LayoutKind.Explicit)]` with 64-byte offsets fixes it, and
it is one of the more common reasons a "parallel" version fails to scale at all.

The measurement to take away is the last row. **The fastest correct answer was the one that
eliminated sharing.** Reach for partitioning first, `Interlocked` second, `lock` third.

## Common Mistakes

- **`volatile` to fix a counter.** `volatile` controls ordering and visibility, not
  atomicity. `volatile int x; x++;` is still a race.
- **`Interlocked` on a `long` on 32-bit.** Plain reads and writes of `long` are not atomic
  there; use `Interlocked.Read`.
- **Mixing `Interlocked` and plain access to the same field.** All access must go through
  `Interlocked` for the guarantees to hold.
- **`if (_x == null) _x = new()`.** Check-then-act. Two threads, two instances.
