---
id: patterns-dsa-perf/011-find-missing-number
title: "Find the one missing number from 0..N — and explain three solutions on different axes"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: junior
companies: []
tags: [array, xor, math, hashing]
estimated_minutes: 10
---

## Problem

An array contains `n` distinct integers taken from the range `[0, n]` — so exactly one value is missing. Find it.

```text
[0, 1, 3]       → 2
[1, 2, 3]       → 0
[0, 1, 2, 3]    → 4
```

Constraints in the typical interview framing:

- O(n) time.
- O(1) extra space.
- Don't sort the array (that's O(n log n)).

Give three solutions and rank them on three axes: time, space, overflow safety.

## Clarifying Questions

- Range is exactly `[0, n]` (inclusive both ends, n+1 possible values, n present)?
- Is `int` the right element type, or could the values exceed `int.MaxValue`?
- Is the array allowed to be reordered, or must we treat it as read-only?
- Confirm exactly one number is missing — not "≥ one".

## Solution

```csharp
// XOR — overflow-safe, branch-free, O(n) time, O(1) space.
public static int FindByXor(ReadOnlySpan<int> nums)
{
    int xor = 0;
    for (int i = 0; i <= nums.Length; i++) xor ^= i;
    for (int i = 0; i < nums.Length; i++)  xor ^= nums[i];
    return xor;
}

// Sum — straightforward but watch the accumulator.
public static int FindBySum(ReadOnlySpan<int> nums)
{
    long n = nums.Length;
    long expected = n * (n + 1) / 2;
    long actual = 0;
    for (int i = 0; i < n; i++) actual += nums[i];
    return (int)(expected - actual);
}

// HashSet — easy to write, O(n) time, O(n) space.
public static int FindBySet(ReadOnlySpan<int> nums) { /* ... */ }
```

## Walkthrough

**XOR.** The key property: `a ^ a = 0` and `a ^ 0 = a`, so XOR-ing a list of numbers with itself collapses to zero, and any unique element survives. Strategy:

```text
xor 0..n all together  =  0 ^ 1 ^ 2 ^ ... ^ n
xor again with present numbers  =  cancels every present number
                                 =  the missing one
```

Branch-free, no allocation, no overflow risk regardless of input range. Survives `int.MaxValue`-sized inputs without issue.

**Sum.** The expected sum of `[0..n]` is `n(n+1)/2`. Subtract the actual sum to get the missing one. Simple and obvious — but the accumulator must be `long` because `n(n+1)/2` exceeds `int.MaxValue` for `n ≥ 65535`. The kata's `Sum_method_handles_large_n_without_overflow` test catches this with `n = 100_000`.

**HashSet.** Trivially correct: insert all, walk `0..n`, return the first not present. O(n) time but allocates an `int`-sized hash set. Also `O(n log n)` per insert in the worst case if hash collisions chain; .NET's `HashSet<int>` uses identity hashing for ints, so it's actually `O(1)` amortised. Use this when you need to find *all* missing numbers, not just one.

```text
For input [0, 1, 3]:
XOR steps: 0^1^2^3 = 0   (xor 0..n)
           ^0       = 0
           ^1       = 1
           ^3       = 2   (xor present)
                       → result = 2
```

**Why XOR is the textbook answer for this problem.** It's the only one that's simultaneously O(n) time, O(1) space, and overflow-immune. The sum approach trades simplicity for overflow risk; the set approach trades simplicity for memory. XOR is symmetric, allocation-free, and handles edge cases (empty array, all-zero, MAX_INT-sized N) without special casing.

## Tradeoffs

- **XOR is fastest in practice** on modern CPUs — XOR is a single-cycle op, no branches.
- **Sum is more readable** to non-bit-twiddlers and easier to extend (e.g., "find two missing numbers" needs sum-of-squares plus sum, which is a fun follow-up).
- **HashSet generalises** — handles "more than one missing", "find duplicates", "find missing in unsorted unbounded range" without rewriting.
- **Sort + linear scan** is O(n log n), in-place, but mutates the input. Acceptable when the caller doesn't mind.

## Alternatives

1. **Cyclic sort.** If values are `[0, n]`, swap each value into its index slot (`while arr[i] != i: swap arr[i] with arr[arr[i]]`). After one pass, the missing value is at the index where `arr[i] != i`. O(n) time, O(1) space, mutating.
2. **Two missing numbers.** Get sum-of-array vs sum-of-range to find `a + b`; sum-of-squares vs expected to find `a² + b²`. Two equations, two unknowns. Solve.
3. **Range `[1, n]` instead of `[0, n]`.** Same approach, off-by-one in the loop bounds.
4. **Floats / non-integer types.** Sum approach works with `decimal`; XOR doesn't. HashSet works on any `IEquatable<T>`.

## Follow-up Questions

- Why does the XOR solution work even if the array isn't sorted?
- Modify it for "the array contains 0..n with **two** numbers missing". (Hint: XOR gets you `a ^ b`. Then find a bit where they differ, partition.)
- What if duplicates are allowed? E.g., array of length n+1 over `[0, n]` — find the duplicate.
- Why does `n * (n + 1) / 2` not overflow when both intermediates are positive? When does it actually overflow?
- How would you adapt this to a streamed input where the array is read once and discarded?

## Common Mistakes

- `int expected = n * (n + 1) / 2` — overflows for `n ≥ 65535`. Use `long`.
- Initial `xor = nums[0]` instead of `xor = 0`. Edge case: empty array.
- Iterating XOR loop to `< n` instead of `<= n`. Off-by-one — drops the upper bound.
- Allocating `bool[n+1]` and assuming it's free. Allocates n+1 bytes; XOR is one int.
- Sorting and walking — O(n log n), unnecessary, mutating.
