---
id: patterns-dsa-perf/012-rotate-array
title: "Rotate an array right by k in place — and explain why three reverses beat one shift"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: mid
companies: []
tags: [array, in-place, rotation, reverse]
estimated_minutes: 15
---

## Problem

Rotate an `int[]` to the right by `k` positions, in place, with `O(1)` extra space.

```text
[1,2,3,4,5,6,7]  k=3  →  [5,6,7,1,2,3,4]
[1,2,3]          k=0  →  [1,2,3]
[1,2,3,4,5]      k=7  →  [4,5,1,2,3]   (k normalises mod n)
[1,2,3,4,5]      k=-1 →  [2,3,4,5,1]   (negative = left rotation)
```

Most candidates write the obvious "shift one step k times" loop — `O(n*k)` time. Better candidates allocate a copy. The textbook answer uses **three reverses** and runs in `O(n)` time, `O(1)` space, in place.

## Clarifying Questions

- Is `k` always non-negative? Real callers may pass negative for left-rotation.
- Can `k > n`? Should that be normalised or rejected?
- Mutate the input or return a new array? Affects API shape.
- Do we need to support arbitrary `T`, or is `int` enough?

## Solution

```csharp
public static void RotateInPlace(int[] arr, int k)
{
    int n = arr.Length;
    if (n <= 1) return;
    k = ((k % n) + n) % n;          // normalise negative / oversized k
    if (k == 0) return;

    Reverse(arr, 0, n - 1);          // entire array
    Reverse(arr, 0, k - 1);          // first k
    Reverse(arr, k, n - 1);          // remaining n-k
}
```

## Walkthrough

The trick is to recognise that a right-rotation by `k` is equivalent to:

```text
1. Reverse the entire array.
2. Reverse the first k elements.
3. Reverse the remaining n-k elements.
```

Step-by-step on `[1,2,3,4,5,6,7]` with `k=3`:

```text
Start:               [1, 2, 3, 4, 5, 6, 7]
Reverse all:         [7, 6, 5, 4, 3, 2, 1]
Reverse first k=3:   [5, 6, 7, 4, 3, 2, 1]
Reverse last n-k=4:  [5, 6, 7, 1, 2, 3, 4]
```

Why does it work? The right-rotation moves the last `k` elements to the front, preserving their order, and the first `n-k` elements to the back, preserving their order. Reversing the whole array reverses both segments. Then the two local reverses un-reverse each segment back to its original order — but the segments are now in their target positions.

```text
Original:           [A | B]      A = first n-k, B = last k
Right-rotate by k:  [B | A]      target

Step 1: reverse all → [B' | A']    where ' denotes reversed
Step 2: reverse [0, k) → [B | A']
Step 3: reverse [k, n) → [B | A]   ← target
```

**Time complexity.** Each reverse is O(length). Total work: `O(n) + O(k) + O(n-k) = O(n)`.
**Space complexity.** `O(1)` — three swaps in place, no allocation.

**Negative k handling.** `((k % n) + n) % n` normalises any signed `k` into `[0, n)`. Why two `% n`? In C#, `-1 % 5 == -1` (not `4`), so a single `% n` leaves negatives. Adding `n` then taking `% n` again pulls it into the canonical range.

```text
k = -1, n = 5:  (-1 % 5) = -1
                (-1 + 5) = 4
                (4 % 5)  = 4   → rotate right by 4 ≡ rotate left by 1 ✓
```

**Cyclic-replacements alternative.** Another `O(n)` `O(1)` approach: swap each element directly into its final position, following the cycle. For `gcd(n, k) > 1`, multiple cycles exist — needs careful bookkeeping. The reverses are simpler and equally fast in practice.

## Tradeoffs

- **Three-reverses is canonical.** Easy to explain, easy to verify.
- **Naive shift-by-one (n*k)** times out on n=10⁶, k=500. Don't ship it.
- **Allocate-and-copy** is O(n) time, O(n) space. Use when the input is read-only or when you can afford the allocation. Two `Array.Copy` calls beats element-by-element loops.
- **Cyclic replacements** match the reverse approach in big-O but are harder to write and review.
- **Span-based generic** (`Span<T>`) generalises to any element type without allocation. The kata's `int[]` form is for clarity.

## Alternatives

1. **`Span<T>.Reverse()`** — built-in, in place, O(n). Replaces the manual `Reverse` helper.
2. **`Buffer.BlockCopy`** for the copy variant — bypasses element type checks. Marginally faster for large primitive arrays.
3. **Linked list / `LinkedList<T>` rotation** — different data structure, different algorithm: cut and re-attach the tail. O(k) to walk to the cut point.
4. **Lazy "rotated view"** — wrap the array in a struct that maps logical-index → physical-index. Zero data movement; reads pay one modulo per access. Useful for read-heavy workloads.

## Follow-up Questions

- Generalise the implementation to `Span<T>` so it works for any type, not just `int`.
- The interviewer says "rotate left by k" instead. What changes? (Use three reverses with `n-k` instead of `k`, or rotate right by `n - (k % n)`.)
- For a doubly-linked list of n nodes, what's the rotation algorithm? What's its complexity?
- Why does the cyclic-replacements approach need a `gcd` check?
- How would you rotate a 2D matrix 90° clockwise, in place?

## Common Mistakes

- `k % n` without the double-mod for negatives.
- Allocating a new array when the spec says in-place.
- Forgetting to handle `k = 0` and `k = n` — both are no-ops but a naive loop runs n iterations swapping with itself.
- Off-by-one in the `Reverse(arr, k, n - 1)` call — using `n` instead of `n - 1` overruns.
- Failing to early-exit on `n <= 1` — single-element arrays would still try to mod by 0 in some implementations.
