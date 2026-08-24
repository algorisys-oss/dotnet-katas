---
id: "phase-04/001-how-the-gc-decides"
title: "Generations, and Why Cheap Garbage Is Actually Cheap"
phase: 4
sequence: 1
difficulty: "intermediate"
tags: ["gc", "memory", "generations", "loh"]
prerequisites: ["phase-01/001-value-and-reference-types"]
estimated_minutes: 14
---

## Concept

Allocating on the managed heap is a **pointer bump**: add the object size to the allocation
pointer, check it is still inside the current allocation context, write the method table
pointer. A handful of instructions, no free-list search.

The cost is deferred to collection, and the GC is built on one empirical observation — the
**generational hypothesis**: most objects die very young, and objects that have survived a
while will probably keep surviving.

So the heap is split:

- **Gen 0** — the nursery. Everything under 85,000 bytes is born here.
- **Gen 1** — survived one collection. A buffer between the nursery and the long-lived heap.
- **Gen 2** — survived twice or more. Collected only during a full GC.
- **LOH** — objects ≥ 85,000 bytes, allocated directly, collected with gen 2, and **not
  compacted** by default.

A gen 0 collection marks from the roots, copies the survivors into gen 1, and resets the
allocation pointer. **Dead objects are never touched.** Cost is proportional to what
survives, not to what died.

## Key Insight

> The GC charges you for objects that live, not objects that die. A million short-lived
> allocations can be cheaper than ten thousand that accidentally survive.

:::visual gc-generations

## Experiment

```csharp
static void Report(string label) =>
    Console.WriteLine($"{label,-22} gen0={GC.CollectionCount(0),3} gen1={GC.CollectionCount(1),3} " +
                      $"gen2={GC.CollectionCount(2),3} heap={GC.GetTotalMemory(false) / 1024,7:N0} KB");

Report("start");

// A million objects that die immediately.
for (var i = 0; i < 1_000_000; i++) { var tmp = new byte[64]; GC.KeepAlive(tmp); }
Report("1M short-lived");

// A hundred thousand that are all kept alive.
var kept = new List<byte[]>(100_000);
for (var i = 0; i < 100_000; i++) kept.Add(new byte[64]);
Report("100k retained");

// One large object: straight to the LOH.
var big = new byte[100_000];
Console.WriteLine($"big array generation: {GC.GetGeneration(big)}");
Console.WriteLine($"64-byte generation:   {GC.GetGeneration(new byte[64])}");

GC.KeepAlive(kept);
```

## Expected Output

```
start                  gen0=  0 gen1=  0 gen2=  0 heap=     49 KB
1M short-lived         gen0= 14 gen1=  0 gen2=  0 heap=    296 KB
100k retained          gen0= 15 gen1=  0 gen2=  0 heap=  9,448 KB
big array generation: 2
64-byte generation:   0
```

A **million** allocations cost fourteen gen 0 collections and left the live heap under
300 KB — the dead objects were never touched, let alone copied. Then **a tenth** as many
allocations, merely by being *retained*, grew the heap to 9.4 MB, which the GC will now trace
on every future collection. Same allocator, two orders of magnitude difference in cost,
decided entirely by survival. And the 100 KB array reports generation 2, because anything on
the LOH is collected with gen 2.

## Challenge

1. Change `new byte[64]` to `new byte[100_000]` in the first loop (reduce the iterations to
   10,000). Watch gen 2 counts climb. Explain why LOH allocation is far more expensive than
   its size alone suggests.
2. Add `GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency` and re-run. What changes,
   and what does the runtime give up to achieve it?
3. Subscribe to an event on a long-lived static object from a short-lived one, and never
   unsubscribe. Create a million of the short-lived objects. Which generation does the heap
   grow in, and why is the *publisher* holding the *subscriber* alive?

## Deep Dive

**Server GC vs Workstation GC** is the single biggest tuning knob, and it is one line of
csproj. Server GC (`<ServerGarbageCollection>true</ServerGarbageCollection>`, the default
for ASP.NET Core) gives each core its own heap and its own GC thread, so allocation from
many threads does not contend and collection runs in parallel. It uses substantially more
memory and is wrong for a CLI tool or a memory-capped container. Workstation GC is the
default for console apps.

**Background gen 2 GC** does the marking phase concurrently with your threads running, so a
full collection no longer means a multi-second stop. Gen 0 and gen 1 collections still
suspend all managed threads, but they are short — typically well under a millisecond.

**The LOH** is where fragmentation lives. Because it is swept rather than compacted, a
pattern of allocating variously-sized large buffers leaves gaps that later allocations
cannot use, and the process grows even though live bytes do not.
`GCSettings.LargeObjectHeapCompactionMode` forces a compacting collection, but it is
expensive and blocking. The real answer is `ArrayPool<T>.Shared` — rent and return fixed-size
buffers instead of allocating new ones.

## Common Mistakes

- **Calling `GC.Collect()`.** It forces a full blocking collection, promotes everything that
  happens to be alive, and reliably makes things worse. In production code it is almost
  always wrong.
- **Treating "allocations" as the metric.** The number that matters is *survivors*, and
  therefore gen 2 collection count.
- **`new byte[87_000]` in a loop.** Just over the LOH threshold. Pool it.
- **Undisposed event subscriptions and static caches.** Every full GC pays to trace them,
  forever.
