---
id: patterns-dsa-perf/010-binary-search
title: "Implement binary search and explain why mid = (lo + hi) / 2 was a 9-year bug in java.util.Arrays"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: junior
companies: []
tags: [array, binary-search, overflow, lower-bound]
estimated_minutes: 15
---

## Problem

Standard binary search on a sorted `int[]`: return the index of `target` or `-1` if absent.

```csharp
int IndexOf(int[] sorted, int target);
```

Then two follow-ups that separate juniors from mids:

1. Implement **lower-bound** (first index `≥ target`) and **upper-bound** (first index `> target`). What's the difference, and why does subtracting them give the count of `target`?
2. Why is `int mid = (lo + hi) / 2` a bug? When does it bite?

## Clarifying Questions

- Sorted ascending, descending, or unspecified? Most binary search assumes ascending.
- Are duplicates allowed? Affects lower/upper bound semantics.
- What should we return on duplicates — first match, last match, any match? `IndexOf` is "any"; lower/upper-bound is more specific.
- Empty array — special-case or fall through naturally?

## Solution

```csharp
public static int IndexOf(ReadOnlySpan<int> sorted, int target)
{
    int lo = 0, hi = sorted.Length - 1;
    while (lo <= hi)
    {
        int mid = lo + (hi - lo) / 2;        // overflow-safe
        int v = sorted[mid];
        if (v == target) return mid;
        if (v < target) lo = mid + 1;
        else            hi = mid - 1;
    }
    return -1;
}

public static int LowerBound(ReadOnlySpan<int> sorted, int target)
{
    int lo = 0, hi = sorted.Length;          // half-open: [lo, hi)
    while (lo < hi)
    {
        int mid = lo + (hi - lo) / 2;
        if (sorted[mid] < target) lo = mid + 1;
        else                      hi = mid;
    }
    return lo;
}
```

## Walkthrough

**The overflow bug.** Famously, `java.util.Arrays.binarySearch` had `int mid = (low + high) / 2` for nine years. On arrays of size > 2³⁰ (about 1 billion ints — 4 GB), `low + high` overflows signed `int.MaxValue` and wraps to a negative number. `mid` becomes negative; the next array access throws `IndexOutOfRangeException`. Joshua Bloch wrote it up on the Google Research blog in 2006. The fix is `lo + (hi - lo) / 2`, which never overflows because `(hi - lo)` is bounded by the array length (a non-negative `int`), so adding it to `lo` is safe.

In .NET this matters less because arrays max out at 2³¹ - 1 elements (and most large allocations hit `Array.MaxLength` ≈ 2.1 billion before that). But the same arithmetic shows up in interval search over computed bounds — e.g., binary searching a `long` value range — where the inputs can absolutely exceed `int.MaxValue`. The pattern is "subtract first, then add" — `lo + (hi - lo) / 2` — and you should write it that way reflexively.

**Closed vs half-open intervals.** The `IndexOf` version uses a *closed* interval `[lo, hi]`: when `lo > hi`, the search space is empty. The lower/upper-bound versions use a *half-open* interval `[lo, hi)`: when `lo == hi`, empty. The half-open version is easier to reason about for "find the position where target should be inserted":

```text
LowerBound(arr, target) → first index i such that arr[i] ≥ target
                         (returns arr.Length if no such index exists)
UpperBound(arr, target) → first index i such that arr[i] > target
                         (returns arr.Length if no such index exists)

Count of target in arr = UpperBound(arr, target) - LowerBound(arr, target)
```

```text
arr = [1, 2, 2, 2, 3, 5]
LowerBound(arr, 2) = 1     (first 2)
UpperBound(arr, 2) = 4     (first thing past the 2s)
Count of 2 = 4 - 1 = 3 ✓
```

**Loop invariants.** Each variant has a tight invariant that makes the code obviously correct:

- **`IndexOf` (closed):** `target ∈ arr` ⇒ `target ∈ arr[lo..hi]`. When the interval is empty, target isn't present.
- **`LowerBound` (half-open):** answer ∈ `[lo, hi]`. When `lo == hi`, that's the answer.

The loop condition (`<=` vs `<`) and the update (`hi = mid - 1` vs `hi = mid`) follow directly from which invariant you chose. Mixing them (e.g., closed loop with half-open update) creates infinite loops or off-by-one bugs.

## Tradeoffs

- **`Array.BinarySearch` is in the BCL** — use it for vanilla "find any match". For lower/upper bound semantics, you need `~` of the negative return value plus careful interpretation; rolling your own is cleaner.
- **Linear search beats binary on small arrays.** Below ~32 elements, the branch mispredicts and cache effects make linear faster on modern hardware. The BCL switches strategies internally.
- **Branchless binary search** uses `mid = lo + (hi - lo) / 2; lo = arr[mid] < target ? mid+1 : lo; hi = arr[mid] >= target ? mid : hi;` — eliminates the conditional branch. Faster on predictable inputs, marginally slower on random.

## Alternatives

1. **Interpolation search** — guesses `mid` proportional to `(target - arr[lo]) / (arr[hi] - arr[lo])`. O(log log n) average for uniformly-distributed data; falls back to O(n) worst case.
2. **Galloping / exponential search** — first find the range with doubling, then binary search inside. Useful when you don't know the array size, e.g., searching infinite/streamed sequences.
3. **`SortedSet<T>` / `SortedDictionary<TKey, TValue>`** — when you also need insert/delete in log time. Backed by a red-black tree.
4. **`ImmutableSortedSet<T>`** — same complexity, immutable snapshots.

## Follow-up Questions

- Why must the `lo + (hi - lo) / 2` form be used over `(lo + hi) / 2` even when both are positive?
- How would you binary-search on a function `int → bool` that's monotonic? (Predicate-based binary search.)
- Convert the iterative version to recursive. What's the tradeoff?
- How do you binary-search a rotated sorted array, like `[6, 7, 8, 1, 2, 3, 4, 5]`?
- Why does `Array.BinarySearch` return `~insertionPoint` for misses instead of just `-1`?

## Common Mistakes

- `(lo + hi) / 2` overflow on large indices.
- Forgetting `lo = mid + 1` / `hi = mid - 1` in the closed-interval version → infinite loop.
- Using `<` instead of `<=` in the closed-interval loop condition → fails on single-element arrays where `lo == hi`.
- Returning `mid` directly in lower-bound when the value isn't equal to target.
- Mixing closed and half-open conventions within the same function.
