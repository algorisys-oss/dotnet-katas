---
id: "phase-08/002-locks-and-contention"
title: "What a lock Costs When Someone Else Wants It"
phase: 8
sequence: 2
difficulty: "intermediate"
tags: ["lock", "monitor", "contention", "deadlock"]
prerequisites: ["phase-08/001-atomicity-and-interlocked"]
estimated_minutes: 14
---

## Concept

`lock (obj) { ... }` compiles to `Monitor.Enter(obj, ref taken)` and a `finally` with
`Monitor.Exit(obj)`. The cost depends entirely on contention:

- **Uncontended** — a compare-exchange on the object's header word. Tens of nanoseconds,
  entirely in user mode.
- **Contended** — `Monitor` first *spins* for a short budget, betting the holder will release
  quickly. If that fails, the thread **parks** in a kernel wait. The park-and-wake round trip
  is on the order of a microsecond: roughly a thousand times the uncontended cost.

The consequence is that throughput through a lock is capped at one thread, regardless of core
count. A 10 µs critical section caps you at 100,000 operations per second across the whole
machine, and adding cores makes the waiting worse, not better.

Locks are **reentrant** — the owning thread can re-enter without deadlocking, tracked by a
recursion count. That is convenient and it hides bugs, because it means a method can acquire
a lock it did not know it already held.

## Key Insight

> An uncontended lock is nearly free. A contended lock costs a kernel transition per waiter
> and serialises everything inside it. Shrink the section, do not just make it correct.

:::visual lock-contention

## Experiment

```csharp
using System.Diagnostics;

var gate = new object();
var data = new List<int>();

// A wide critical section: expensive work happens while holding the lock.
static int Expensive(int i) { var h = i; for (var k = 0; k < 2000; k++) h = h * 31 + k; return h; }

var sw = Stopwatch.StartNew();
Parallel.For(0, 20_000, i => { lock (gate) { data.Add(Expensive(i)); } });
Console.WriteLine($"wide  critical section : {sw.ElapsedMilliseconds,5} ms");

data.Clear();
sw.Restart();
Parallel.For(0, 20_000, i =>
{
    var value = Expensive(i);                  // compute OUTSIDE the lock
    lock (gate) { data.Add(value); }
});
Console.WriteLine($"narrow critical section: {sw.ElapsedMilliseconds,5} ms");

// Uncontended cost, for scale.
sw.Restart();
for (var i = 0; i < 20_000_000; i++) lock (gate) { }
Console.WriteLine($"20M uncontended locks  : {sw.ElapsedMilliseconds,5} ms");

// Reentrancy is allowed and silent.
lock (gate) { lock (gate) { Console.WriteLine("re-entered the same lock — no deadlock"); } }

// Lock ordering: the classic deadlock, avoided by always taking A before B.
var a = new object(); var b = new object();
static void Ordered(object first, object second, string name)
{
    lock (first) { Thread.Sleep(10); lock (second) Console.WriteLine($"  {name} got both"); }
}
var t1 = Task.Run(() => Ordered(a, b, "T1"));
var t2 = Task.Run(() => Ordered(a, b, "T2"));   // SAME order — safe
await Task.WhenAll(t1, t2);
```

## Expected Output

```
wide  critical section :   349 ms
narrow critical section:    18 ms
20M uncontended locks  :   590 ms
re-entered the same lock — no deadlock
  T2 got both
  T1 got both
```

Same work, same result, roughly **an order of magnitude faster** purely from moving the
computation outside the lock. And 20 million *uncontended* acquisitions cost a few hundred
milliseconds — tens of nanoseconds each. The lock is not the problem; holding it is.

## Challenge

1. Change the last block so `T2` takes `b` then `a`. It deadlocks. Then fix it by ordering
   the locks consistently, and explain why consistent ordering is a *global* property of the
   program.
2. Replace `lock` with `SpinLock` for the narrow section and measure. When is spinning
   better, and when is it much worse?
3. Time `lock` versus `ReaderWriterLockSlim` for a 95%-read workload. At what read/write ratio
   does the reader-writer lock start winning?

## Deep Dive

**Lock on a private, readonly, dedicated object.** Never lock on `this`, on a `Type`, or on a
string. `lock (this)` lets any external caller participate in your locking and deadlock you
from outside; `lock (typeof(X))` is process-wide; and interned string literals mean
`lock ("key")` may be shared with completely unrelated code. `private readonly object _gate = new();`
is the only form worth writing.

**Deadlock needs four conditions simultaneously** — mutual exclusion, hold-and-wait, no
pre-emption, and circular wait. You can only realistically attack the last one, which is why
**consistent lock ordering** is the practical rule: define a global order over your locks and
never take them out of order. `Monitor.TryEnter(obj, timeout)` gives you a way to detect a
violation rather than hang, which is useful in diagnostics but is not a fix.

**`lock` cannot contain an `await`** because `Monitor` is thread-affine — the entering thread
must exit, and a continuation may resume elsewhere. The compiler rejects it. `SemaphoreSlim`
with `WaitAsync` is the async-safe replacement, at the cost of losing reentrancy.

.NET 9 adds `System.Threading.Lock`, a dedicated type that `lock` recognises. It is slightly
faster than object-header monitors and, more importantly, makes "what is this lock
protecting" explicit in the field declaration.

## Common Mistakes

- **Doing work inside the lock that does not touch shared state.** The 7× above.
- **`lock (this)` / `lock (typeof(T))` / `lock ("literal")`.** Exposes your lock to strangers.
- **Calling out to unknown code while holding a lock** — an event, a virtual method, a
  callback. You have no idea what it locks.
- **Inconsistent lock ordering.** The only deadlock condition you can actually control.
- **Relying on reentrancy.** It hides the fact that you cannot say which locks you hold.
