---
id: "phase-08/003-the-memory-model"
title: "The Memory Model: Why Your Writes Arrive Out of Order"
phase: 8
sequence: 3
difficulty: "advanced"
tags: ["memory-model", "volatile", "barriers", "reordering"]
prerequisites: ["phase-08/002-locks-and-contention"]
estimated_minutes: 15
---

## Concept

Your source has an order. The machine does not have to honour it.

Three separate layers may reorder memory operations:

1. **The C# compiler** — limited, but real.
2. **The JIT** — may hoist a loop-invariant read into a register, so a loop never re-reads
   the field at all.
3. **The CPU** — store buffers, out-of-order execution, and cache coherency mean writes
   become visible to other cores in an order that is not necessarily the order they were
   issued.

Every layer preserves the illusion perfectly *for a single thread*. Across threads, the
illusion breaks.

`volatile` constrains this. A volatile **write** is a release: nothing before it may move
after it. A volatile **read** is an acquire: nothing after it may move before it. That is
precisely what the flag-and-data pattern needs. `lock` and `Interlocked` give you full
fences, which is why correctly locked code never needs `volatile`.

x86/x64 has a strong memory model and hides most of this. **ARM does not.** Code that has run
correctly on Intel servers for years can fail the first week it runs on ARM, which is no
longer a hypothetical.

## Key Insight

> `volatile` is about *ordering and visibility*, not atomicity. It stops the JIT caching a
> field in a register and stops the CPU reordering around it. It does not make `x++` safe.

:::visual memory-model

## Experiment

```csharp
using System.Diagnostics;

// 1. The JIT hoists a non-volatile read out of the loop — the loop never sees the change.
var h = new Hoisting();
var spinner = new Thread(h.Spin) { IsBackground = true };
spinner.Start();
Thread.Sleep(200);
h.Stop();
Console.WriteLine(spinner.Join(1000)
    ? $"loop exited after {h.Spins:N0} spins"
    : "loop NEVER EXITED — the read was hoisted into a register");

// 2. Store/load reordering. Under a strong model this is rare; run it enough and it appears.
int x = 0, y = 0, r1 = 0, r2 = 0, anomalies = 0;
for (var i = 0; i < 200_000; i++)
{
    x = y = r1 = r2 = 0;
    var t1 = Task.Run(() => { x = 1; r1 = y; });
    var t2 = Task.Run(() => { y = 1; r2 = x; });
    Task.WaitAll(t1, t2);
    if (r1 == 0 && r2 == 0) anomalies++;      // "impossible" by sequential reasoning
}
Console.WriteLine($"r1==0 && r2==0 observed {anomalies} times in 200,000 runs");

// 3. Full fences make the reordering impossible.
Console.WriteLine($"Interlocked.MemoryBarrier / Volatile.Write are full and release fences");
Volatile.Write(ref x, 1);
Console.WriteLine($"Volatile.Read(x) = {Volatile.Read(ref x)}");

class Hoisting
{
    private bool _stop;                       // try adding: private volatile bool _stop;
    private int _spins;

    public void Spin() { while (!_stop) _spins++; }
    public void Stop() => _stop = true;
    public int Spins => _spins;
}
```

## Expected Output

```
loop NEVER EXITED — the read was hoisted into a register
r1==0 && r2==0 observed 254 times in 200,000 runs
Interlocked.MemoryBarrier / Volatile.Write are full and release fences
Volatile.Read(x) = 1
```

In a Release build the spin loop typically hangs forever: the JIT proved `_stop` is not
modified inside the loop and cached it in a register. Add `volatile` and it exits promptly.
And case 2 produces an outcome that no interleaving of the two threads can explain —
sequential reasoning says at least one of `r1`, `r2` must be 1.

## Challenge

1. Add `volatile` to `_stop` and re-run case 1 in **Release**. Confirm it exits. Then explain
   why it probably exited even without `volatile` in a Debug build.
2. Replace the plain assignments in case 2 with `Volatile.Write` / `Volatile.Read`. Do the
   anomalies stop? Now try `Interlocked.MemoryBarrier()` between the write and the read, and
   explain which fence you actually needed.
3. Write the double-checked-locking singleton *without* `volatile` and describe the exact
   interleaving that hands a caller a partially-constructed object.

## Deep Dive

**Double-checked locking** is the canonical example that needs `volatile`:

```csharp
private static volatile Singleton? _instance;      // volatile is REQUIRED
private static readonly object _gate = new();

public static Singleton Instance
{
    get
    {
        if (_instance is null)                     // fast path, no lock
            lock (_gate)
                if (_instance is null)
                    _instance = new Singleton();
        return _instance;
    }
}
```

Without `volatile`, the write `_instance = new Singleton()` is really two steps: allocate and
initialise the object, then publish the reference. Those may become visible to another core
in the opposite order. A second thread taking the fast path can see a non-null `_instance`
pointing at an object whose constructor has not finished. The bug is rare, load-dependent,
and essentially undebuggable.

The honest advice: **do not write this**. `Lazy<T>` with the default
`LazyThreadSafetyMode.ExecutionAndPublication` is correct, tested, and one line. A `static
readonly` field initialised inline is even simpler and is guaranteed correct by the CLR's
type-initialisation rules.

The general rule for the memory model is the same shape: if you find yourself reasoning about
fences, you are probably one level too low. Use `lock`, `Interlocked`, `Lazy<T>`, immutable
data, or a concurrent collection. Reserve `volatile` for the one pattern it genuinely fits —
a simple flag polled by one thread and set by another.

## Common Mistakes

- **`volatile` as a substitute for a lock.** It orders single accesses; it does not make
  compound operations atomic.
- **A `bool` cancellation flag without `volatile`.** The classic hang, and it only appears in
  Release.
- **Testing concurrency on x64 only.** ARM reorders far more aggressively.
- **Hand-rolled double-checked locking.** Use `Lazy<T>`.
- **`volatile` on a `long` on 32-bit, or on a struct field.** Not supported for types larger
  than a word.
