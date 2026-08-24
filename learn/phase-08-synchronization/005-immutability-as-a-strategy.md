---
id: "phase-08/005-immutability-as-a-strategy"
title: "The Synchronization You Do Not Have to Write"
phase: 8
sequence: 5
difficulty: "intermediate"
tags: ["immutability", "records", "concurrency", "design"]
prerequisites: ["phase-08/004-async-safe-coordination"]
estimated_minutes: 12
---

## Concept

Every lock in the previous four katas exists to stop one thread seeing another's
half-finished write. If there are no writes, there is nothing to see.

**Immutable data needs no synchronization at all.** Any number of threads may read it
concurrently, forever, with zero coordination. That is not a trick — it is the removal of
the problem.

The pattern for state that must change is **copy-and-swap**:

1. Read the current reference (atomic — it is a word-sized read).
2. Build a *new* object with the change applied.
3. Publish it with a single atomic reference assignment, usually
   `Interlocked.CompareExchange`.

Readers either see the old complete object or the new complete object. Never a mixture. No
reader ever blocks, and there is no lock to order, forget, or deadlock on.

The cost is allocation per write. That trade is excellent for read-mostly data — routing
tables, configuration, feature flags, caches — and poor for write-heavy hot paths.

## Key Insight

> Readers of immutable data need no lock, because there is no moment when the data is
> inconsistent. Writers pay an allocation instead of a lock.

## Experiment

```csharp
using System.Collections.Immutable;
using System.Diagnostics;

// A read-mostly registry, updated by copy-and-swap (see the class below).
var registry = new Registry();
var sw = Stopwatch.StartNew();

var writer = Task.Run(() => { for (var i = 0; i < 2_000; i++) registry.Set($"k{i % 50}", i); });
var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
{
    var seen = 0;
    for (var i = 0; i < 200_000; i++)
    {
        var snapshot = registry.Current;        // no lock, ever
        seen += snapshot.Count;                 // and it can never be mid-update
    }
    return seen;
})).ToArray();

await Task.WhenAll(readers.Append(writer));
Console.WriteLine($"4 readers + 1 writer, no locks: {sw.ElapsedMilliseconds} ms");
Console.WriteLine($"final entries: {registry.Current.Count}");

// A record snapshot: `with` produces a new instance, so publication is one reference write.
var config = new Config("api.example.com", 30, false);
var updated2 = config with { TimeoutSeconds = 60 };
Console.WriteLine($"{config}");
Console.WriteLine($"{updated2}");
Console.WriteLine($"original untouched: {config.TimeoutSeconds}");

record Config(string Host, int TimeoutSeconds, bool Verbose);

sealed class Registry
{
    private ImmutableDictionary<string, int> _map = ImmutableDictionary<string, int>.Empty;

    public ImmutableDictionary<string, int> Current => _map;      // lock-free read

    public void Set(string key, int value)
    {
        ImmutableDictionary<string, int> current, updated;
        do
        {
            current = _map;
            updated = current.SetItem(key, value);
        }
        while (Interlocked.CompareExchange(ref _map, updated, current) != current);
    }
}
```

## Expected Output

```
4 readers + 1 writer, no locks: 16 ms
final entries: 50
Config { Host = api.example.com, TimeoutSeconds = 30, Verbose = False }
Config { Host = api.example.com, TimeoutSeconds = 60, Verbose = False }
original untouched: 30
```

Four threads read 800,000 times while a fifth wrote 2,000 times, with no lock anywhere and
no possibility of a torn read.

## Challenge

1. Rewrite `Registry` with a plain `Dictionary` and a `lock` around both reads and writes.
   Benchmark both under 4 readers. At what write ratio does the locked version win?
2. Remove the CAS retry loop and use a plain assignment (`_map = updated`). Construct an
   interleaving where an update is lost. Why does the loop fix it?
3. `ImmutableList<T>.Add` is O(log n), not O(n) — it shares structure with the original.
   Compare it to `list.ToList()` plus `Add` for 100,000 elements.

## Deep Dive

**`ImmutableX` is not `ReadOnlyX`.** `ReadOnlyCollection<T>` is a *view* over a mutable list
— the underlying list can still change under you, so it gives you no thread-safety at all.
`ImmutableList<T>` genuinely cannot change; every "mutation" returns a new instance that
shares most of its internal tree with the original, which is why `Add` is O(log n) rather
than a full copy.

**`ImmutableArray<T>` versus `ImmutableList<T>`** is the choice that matters in practice.
`ImmutableArray<T>` is a struct wrapping a `T[]` — indexing and iteration are as fast as an
array, but every mutation copies the whole thing, so it is O(n). `ImmutableList<T>` is an
AVL tree: O(log n) mutation, but indexing and iteration are meaningfully slower and it
allocates per node. Read-mostly with rare bulk replacement → `ImmutableArray`. Frequent
incremental updates → `ImmutableList`. Building one up → `.ToBuilder()`, which mutates
efficiently and freezes at the end.

**`record` gives you the language-level version.** Value equality, `with` expressions, and
init-only properties together make "produce a modified copy" a one-liner, and a record with
only init-only members of immutable types is deeply immutable and therefore freely shareable.
Note that `record` does *not* make member types immutable — a `record Order(List<Item> Items)`
is a mutable object wearing an immutable hat.

This is the design lesson of the whole phase. Ranked by robustness: **no shared state >
immutable shared state > atomic primitives > locks.** Every step down adds a way to be wrong.

## Common Mistakes

- **`ReadOnlyCollection<T>` mistaken for thread-safe.** It is a view over something mutable.
- **A `record` containing a `List<T>`.** The record is immutable; its contents are not.
- **Copy-and-swap with a plain assignment instead of CAS.** Lost updates under concurrency.
- **`ImmutableList<T>` in a hot indexing loop.** Tree traversal per index; use
  `ImmutableArray<T>`.
- **Immutability for write-heavy state.** You have traded a lock for an allocation per write.
