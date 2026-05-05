---
id: patterns-dsa-perf/017-find-pair-with-sum
title: "Find a pair of numbers summing to a target — and explain when two-pointer beats hash"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: junior
companies: []
tags: [array, hashing, two-pointer, complement]
estimated_minutes: 12
---

## Problem

Given an `int[]` and a target sum, find any pair of distinct positions whose values sum to the target.

```text
[8, 1, 5, 3, 7]  target=10  →  (3, 7) or (8, ... none) → match (3, 7)
[1, 2, 4]        target=100 →  null
[5, 5, 1]        target=10  →  (5, 5)
```

Two solutions to compare:

1. **Hash set** — O(n) time, O(n) space, works on unsorted input.
2. **Two-pointer** — O(n log n) total when sort is needed, O(1) extra space, requires sorted input.

Implement both. Then extend to "find *all* unique pairs".

## Clarifying Questions

- "Pair of distinct positions" or "pair of distinct values"? Affects how we handle `[5, 5]` with target 10.
- Is the input sorted? If yes, two-pointer is the obvious choice.
- Return one pair or all pairs?
- Indices or values? Pair-of-values is more common.

## Solution

```csharp
public static (int A, int B)? FindPairHash(ReadOnlySpan<int> nums, int target)
{
    var seen = new HashSet<int>();
    for (int i = 0; i < nums.Length; i++)
    {
        int complement = target - nums[i];
        if (seen.Contains(complement)) return (complement, nums[i]);
        seen.Add(nums[i]);
    }
    return null;
}

public static (int A, int B)? FindPairTwoPointer(ReadOnlySpan<int> sortedNums, int target)
{
    int lo = 0, hi = sortedNums.Length - 1;
    while (lo < hi)
    {
        int sum = sortedNums[lo] + sortedNums[hi];
        if (sum == target) return (sortedNums[lo], sortedNums[hi]);
        if (sum < target) lo++; else hi--;
    }
    return null;
}
```

## Walkthrough

**Hash approach.** As you scan, you keep a set of values you've already seen. For each new value `x`, the complement is `target - x`. If it's in the set, you've got a pair.

```text
target = 10, nums = [8, 1, 5, 3, 7]
  i=0: x=8,  comp=2,  seen={}     → no, add 8.   seen={8}
  i=1: x=1,  comp=9,  seen={8}    → no, add 1.   seen={8,1}
  i=2: x=5,  comp=5,  seen={8,1}  → no, add 5.   seen={8,1,5}
  i=3: x=3,  comp=7,  seen={...}  → no, add 3.   seen={8,1,5,3}
  i=4: x=7,  comp=3,  seen={...3} → YES → return (3, 7)
```

This is *the* O(n) solution for unsorted inputs. Note "pair" semantics: the returned pair represents two distinct positions; the values may be equal if duplicates exist.

**Two-pointer.** Requires sorted input. `lo` starts at the smallest, `hi` at the largest. Their sum is too small → advance `lo` (need a bigger value). Too big → retreat `hi`.

```text
target = 10, sorted = [1, 3, 5, 7, 8]
  lo=0 hi=4: 1+8=9    < 10 → lo++
  lo=1 hi=4: 3+8=11   > 10 → hi--
  lo=1 hi=3: 3+7=10   → MATCH → return (3, 7)
```

Why does it work? At each step, you've ruled out one element's potential pairings. If `arr[lo] + arr[hi] < target`, `arr[lo]` paired with anything `≤ arr[hi]` will also be too small — so `arr[lo]` cannot be in the answer. Move on. Symmetric argument for the upper end.

The two-pointer technique is O(n) on its own, but if the input arrives unsorted, the total cost is O(n log n) (for sort) + O(n) (for the walk) = O(n log n). The trade is "more time, less space" relative to hash.

**Find all pairs.** Two complications:
1. Avoid emitting (a, b) and (b, a) as separate pairs.
2. Handle the self-pair case: target = `2x` and `x` appears at least twice.

```csharp
public static List<(int A, int B)> FindAllPairsHash(ReadOnlySpan<int> nums, int target)
{
    var counts = new Dictionary<int, int>();
    for (int i = 0; i < nums.Length; i++) counts[nums[i]] = counts.GetValueOrDefault(nums[i]) + 1;

    var result = new List<(int, int)>();
    var seen = new HashSet<int>();
    foreach (var n in counts.Keys)
    {
        int c = target - n;
        if (seen.Contains(n) || seen.Contains(c)) continue;
        if (n == c) { if (counts[n] >= 2) result.Add((n, c)); }
        else if (counts.ContainsKey(c)) result.Add((n, c));
        seen.Add(n);
    }
    return result;
}
```

The `seen` set prevents emitting `(a, b)` then `(b, a)`. The `n == c` branch ensures `(5, 5)` only emits when `5` appears at least twice.

## Tradeoffs

- **Hash version is simplest** for unsorted input. O(n) time, O(n) space.
- **Two-pointer** wins when the input is already sorted or when memory is constrained. O(1) extra space.
- **Find-all-pairs** semantics need careful definition — "all index pairs" vs "all value pairs" change the answer.
- **`HashSet<int>` is fast for primitives.** For complex types, hash computation cost can dominate; consider sort + two-pointer instead.

## Alternatives

1. **Brute force O(n²)** — double loop. Trivial; useful as test oracle. Unusable beyond ~10⁴ elements.
2. **Sort + binary search** — for each `nums[i]`, binary-search for `target - nums[i]`. O(n log n) overall, O(1) extra space (if sort is in-place). Two-pointer is simpler and same big-O.
3. **Range-restricted bitmap** — when values fit in a small range (e.g., 0..255 for byte data), use a bool array instead of HashSet. O(n) time, O(range) space.
4. **Streaming with bloom filter** — for inputs that don't fit in memory; allows false positives, then verifies on a second pass.

## Follow-up Questions

- "Three-sum" — find three numbers summing to a target. Sort + two-pointer with an outer loop. O(n²).
- "Closest pair sum to target" — return the pair whose sum is closest. Two-pointer adaptation.
- For a sorted input where you want the pair with *minimum positive difference*, two-pointer? (No — that's a different problem, single-pointer walk.)
- How does this generalise to `Subset Sum` (any-size subset summing to target)? Why does it become NP-hard?
- For floating-point values, what changes? (Equality is unsafe; use tolerance.)

## Common Mistakes

- Using `HashSet<int>` and adding the value before checking — `[5]` with target `10` returns `(5, 5)` incorrectly.
- Two-pointer on unsorted input — fails silently.
- Returning indices when the spec asks for values, or vice versa.
- "All pairs" forgetting to dedupe — returns `(a, b)` and `(b, a)` separately.
- "Self-pair" in all-pairs — `(x, x)` emitted even when `x` appears only once.
