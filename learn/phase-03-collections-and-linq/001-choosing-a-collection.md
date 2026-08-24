---
id: "phase-03/001-choosing-a-collection"
title: "Choosing a Collection by Its Cost"
phase: 3
sequence: 1
difficulty: "beginner"
tags: ["collections", "complexity", "dictionary"]
prerequisites: ["phase-01/002-boxing-and-equality"]
estimated_minutes: 11
---

## Concept

There are only a handful of shapes underneath every collection in the BCL, and the shape
tells you the cost:

| Type | Shape | Lookup | Insert at end | Insert in middle | Ordered? |
|---|---|---|---|---|---|
| `T[]` | contiguous block | O(n) scan | — | — | insertion |
| `List<T>` | growable array | O(n) scan | amortised O(1) | O(n) shift | insertion |
| `Dictionary<K,V>` | buckets + entry array | O(1) | O(1) | — | insertion (do not rely) |
| `HashSet<T>` | same as Dictionary | O(1) | O(1) | — | insertion (do not rely) |
| `SortedDictionary<K,V>` | red-black tree | O(log n) | O(log n) | O(log n) | by key |
| `SortedList<K,V>` | two sorted arrays | O(log n) | O(n) | O(n) | by key |
| `Queue<T>` / `Stack<T>` | ring buffer / array | — | O(1) | — | FIFO / LIFO |
| `LinkedList<T>` | nodes + pointers | O(n) | O(1) | O(1) *with a node* | insertion |

The two that get chosen wrongly most often are `LinkedList<T>` — whose O(1) insert requires
you to *already hold* the node, and whose per-node allocation and pointer-chasing lose to
`List<T>` for nearly all real sizes — and `SortedList` vs `SortedDictionary`, which have
opposite tradeoffs despite the similar names.

## Key Insight

> `List<T>.Contains` is a linear scan. Replacing it with a `HashSet<T>` is the single most
> common real-world .NET performance fix.

## Experiment

```csharp
using System.Diagnostics;

var data = Enumerable.Range(0, 20_000).ToList();
var list = new List<int>(data);
var set  = new HashSet<int>(data);

var sw = Stopwatch.StartNew();
var found = 0;
foreach (var x in data) if (list.Contains(x)) found++;
Console.WriteLine($"List<T>.Contains    : {sw.ElapsedMilliseconds,5} ms  ({found} found)");

sw.Restart();
found = 0;
foreach (var x in data) if (set.Contains(x)) found++;
Console.WriteLine($"HashSet<T>.Contains : {sw.ElapsedMilliseconds,5} ms  ({found} found)");

// Growth: List<T> doubles its backing array, copying every time.
var grow = new List<int>();
var caps = new List<int>();
for (var i = 0; i < 1000; i++)
{
    grow.Add(i);
    if (caps.Count == 0 || caps[^1] != grow.Capacity) caps.Add(grow.Capacity);
}
Console.WriteLine($"capacities: {string.Join(", ", caps)}");
```

## Expected Output

```
List<T>.Contains    :    38 ms  (20000 found)
HashSet<T>.Contains :     0 ms  (20000 found)
capacities: 4, 8, 16, 32, 64, 128, 256, 512, 1024
```

The list version is O(n²): 20,000 lookups × an average 10,000-element scan — 200 million
comparisons. The set version is O(n) and finishes below the timer's resolution. Both are
"just a `Contains` call" in the source, and the gap grows with the square of your data.

## Challenge

1. Shrink the data to 100 elements and re-run. At what size does `HashSet` stop winning?
   (Below a few dozen, a linear scan over contiguous memory beats hashing — cache locality
   is real.)
2. Pre-size with `new List<int>(20_000)` and count allocations with
   `GC.GetAllocatedBytesForCurrentThread()`. How much does the doubling cost?
3. Build a `Dictionary<string, int>` with 100,000 keys, then look up with keys that differ
   only in case, using `StringComparer.OrdinalIgnoreCase`. Compare against
   `StringComparer.InvariantCultureIgnoreCase`. Explain the gap.

## Deep Dive

`List<T>` growth doubles capacity and copies. Ten thousand `Add` calls on a default-capacity
list allocate roughly a dozen arrays totalling about twice the final size, and every copy
is gen 0 garbage. `new List<T>(expectedCount)` removes all of it — the single cheapest
optimisation available in most code.

`Dictionary<K,V>` stores entries in a flat array with a separate bucket array of indices.
Because entries are appended, enumeration *happens* to be insertion-ordered — and the docs
explicitly say not to rely on it, since a `Remove` puts the slot on a free list and the next
`Add` reuses it out of order.

The string-comparer question matters more than it looks. `Ordinal` comparisons are a
`memcmp`; culture-aware ones invoke ICU collation, which is often an order of magnitude
slower and locale-dependent. For dictionary keys, identifiers, and file paths you want
`StringComparer.Ordinal` or `OrdinalIgnoreCase` essentially always.

## Common Mistakes

- **`list.Contains` inside a loop over another list.** Quadratic, and it looks innocent.
- **Not pre-sizing when the count is known.** Free win, routinely skipped.
- **`LinkedList<T>` "because inserts are O(1)".** Only if you already hold the node — and
  finding it is O(n) with terrible cache behaviour.
- **Relying on dictionary enumeration order.** It works until a `Remove` happens.
