---
id: core/019-collections-fundamentals
title: "Array, List<T>, Dictionary<K,V>, HashSet<T> — pick the right one and explain the cost"
topic: core
subtopic: collections
difficulty: junior
companies: []
tags: [array, list, dictionary, hashset, complexity]
estimated_minutes: 15
---

## Problem

Two Beginner questions in one kata:

1. **What is the difference between an Array, a `List<T>`, and a `Dictionary<TKey, TValue>`?**
2. **How does `HashSet<T>` differ from `List<T>`, and when should you use it?**

For each: show idiomatic usage, name the operations, and give the big-O cost. Then show a real scenario where the wrong choice turns an O(n) problem into O(n²).

## Clarifying Questions

- Is the size known up front? Affects array vs list.
- Do we need ordered iteration? List is ordered; HashSet is not.
- Do we need keyed lookup, or just membership? Dictionary vs HashSet.
- Concurrent access? Then `Concurrent*` types — separate kata.

## Solution

```csharp
// Array — fixed size, fastest indexed access. Right when length is known.
int[] arr = new[] { 10, 20, 30, 40 };
int v = arr[2];               // O(1)

// List<T> — growable backing array. Right for "I'll add items as I go".
var list = new List<int>();
list.Add(1);                  // O(1) amortised
list.Add(2);
int x = list[0];              // O(1)
bool has = list.Contains(99); // O(n)  ← linear scan

// Dictionary<TKey, TValue> — hash table. Right when you look up by a key.
var counts = new Dictionary<string, int>();
counts["alpha"] = 1;          // O(1) average
int c = counts["alpha"];      // O(1) average; throws if missing
counts.TryGetValue("x", out var y);  // O(1), no throw

// HashSet<T> — set membership, fast and unique. Right for "have I seen X?"
var seen = new HashSet<int>();
seen.Add(5);                  // O(1) average; returns false if already present
bool exists = seen.Contains(5);  // O(1) average
```

## Walkthrough

### What backs each one (the runtime view)

```text
Array:      [10][20][30][40]                    contiguous memory, fixed length

List<T>:    [10][20][30][40][_][_]              backing T[] with extra capacity
            ↑                ↑
            count=4          buffer length=6    grows by 2× when full

Dictionary: hash(k) % buckets → bucket → linked list / open addressing of entries
            ┌─────────────────┐
            │ buckets[]       │ — array of bucket heads
            │ entries[]       │ — array of (key, value, next) records
            └─────────────────┘
                              keys hash to a bucket; resolves collisions

HashSet:    same shape as Dictionary but only stores keys (no values).
```

### The cost table

| Operation                       | Array | List<T> | Dictionary<K,V> | HashSet<T> |
|---------------------------------|:-----:|:-------:|:---------------:|:----------:|
| Indexed access `[i]`            | O(1)  | O(1)    | n/a             | n/a        |
| Append                          | n/a (fixed) | O(1) amortised | O(1) average | O(1) average |
| Insert at index                 | n/a   | O(n)    | n/a             | n/a        |
| Remove by index                 | n/a   | O(n)    | n/a             | n/a        |
| Remove by key                   | n/a   | O(n)    | O(1) average    | O(1) average |
| `Contains` / `ContainsKey`      | O(n)  | O(n)    | O(1) average    | O(1) average |
| Iteration                       | O(n)  | O(n)    | O(n)            | O(n)       |
| Memory overhead per element     | ~0    | ~0 (in T[]) | high (bucket + entry) | high (bucket + entry) |

"Average" means under typical distributions. Worst case for hash collisions is O(n) per operation; rare with good hash codes.

### When the choice changes complexity class

```csharp
// Naive — O(|a| × |b|) on a List<int>:
var aList = new List<int>(/* huge */);
var aBig = bList.Count(x => aList.Contains(x));   // each Contains is O(|a|)

// Right — O(|a| + |b|) on a HashSet<int>:
var aSet = new HashSet<int>(aList);
var bBig = bList.Count(x => aSet.Contains(x));    // each Contains is O(1)
```

For 10k × 10k items, List version does 100M comparisons; HashSet version does 20k. That's the difference between "instant" and "8 seconds".

### Common mis-uses

- **Array for "I want to add items"** → you can't. Use `List<T>` and call `.ToArray()` at the end if you need the array shape.
- **List for membership tests** → `Contains` is linear. Use `HashSet<T>` for the "have I seen X?" question.
- **Dictionary as a set** → wastes memory (every value slot empty). Use `HashSet<T>`.
- **List<T> with `[]` indexer for sparse positions** → `list[1000] = x` doesn't work; you'd need to `Add` 1000 placeholders first. Use `Dictionary<int, T>` for sparse keying.

### Insertion order

- **Array, List**: preserves insertion order.
- **Dictionary**: preserves *insertion order* in .NET Core 1.0+ as an implementation detail. Don't rely on it for ordered semantics; for guaranteed order use `OrderedDictionary` or `SortedDictionary`.
- **HashSet**: no order. Iteration sequence is arbitrary and may change between runs.

### Equality semantics

`Dictionary<TKey, TValue>` uses `EqualityComparer<TKey>.Default` by default. For custom types, override `Equals` and `GetHashCode` (see core/016) or pass an `IEqualityComparer<TKey>` to the constructor.

```csharp
var caseInsensitive = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
caseInsensitive["Alpha"] = 1;
caseInsensitive["alpha"]++;     // sees the same key
```

### Memory cost

Empty containers aren't free:

- `new List<int>()` — allocates a header (~32 bytes); first `Add` allocates a `int[4]`.
- `new Dictionary<int, int>()` — allocates ~96 bytes header; first `Add` allocates buckets array + entries array.
- `new HashSet<int>()` — similar to Dictionary.

For tiny sets (≤ 4 items), iterating an array linearly is faster than hashing — the constant factor wins. The BCL's `ImmutableArray.IndexOf` and similar exploit this.

## Tradeoffs

- **Choose by query pattern.** Lookup-by-key → Dictionary. Lookup-by-membership → HashSet. Sequential read → List/Array.
- **Capacity hints save reallocs.** `new List<int>(10_000)` skips the doubling sequence.
- **`IReadOnlyList<T>` / `IReadOnlyDictionary<K,V>`** for return types — caller can't mutate, you keep flexibility on the underlying type.
- **Fixed-length contracts → array.** API parameters that need exact-N shouldn't accept `IList<T>`.

## Alternatives

1. **`SortedDictionary<TKey, TValue>`** — keyed lookup with key ordering. O(log n) operations. Use when you need ordered iteration by key.
2. **`OrderedDictionary`** — preserves insertion order *and* allows index-based access. Niche.
3. **`ImmutableList`, `ImmutableDictionary`** (`System.Collections.Immutable`) — copy-on-write semantics. Useful for snapshot-based concurrency.
4. **`FrozenDictionary` / `FrozenSet`** (.NET 8+) — once built, can't be modified, but read-only access is faster than `Dictionary`. Right for static lookup tables.

## Follow-up Questions

- Why does `List<T>.Add` say "amortised O(1)" instead of just O(1)?
- The default `Dictionary<int, T>` capacity is 0 / minimum 3. What's the resize sequence? (Doubles, picks next prime.)
- For 10k unique integer keys, what's the rough memory cost of `Dictionary<int, int>` vs `int[]`?
- A hot path does `dict.ContainsKey(k); var v = dict[k];` — what's the bug? (Two lookups instead of one. Use `TryGetValue`.)
- Why does iterating a `Dictionary` sometimes return entries in insertion order and sometimes not?

## Common Mistakes

- `list.Contains(x)` in a tight loop on a large list — use `HashSet<T>`.
- Using `Dictionary` when you only need membership — wastes space.
- Mutating a key's hash-affecting fields after inserting — collection becomes silently broken.
- `dict[key]` without checking → throws on miss. Use `TryGetValue` or `GetValueOrDefault`.
- Calling `.ToList()` and then iterating once — wasted allocation; iterate the source directly.
- Returning `List<T>` from an API instead of `IReadOnlyList<T>` — locks the implementation.
