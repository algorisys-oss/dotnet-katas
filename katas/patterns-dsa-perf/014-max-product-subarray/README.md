---
id: patterns-dsa-perf/014-max-product-subarray
title: "Find the contiguous subarray with the largest product — and explain why Kadane's adaptation is wrong"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: mid
companies: []
tags: [array, dynamic-programming, subarray, sign-flip]
estimated_minutes: 20
---

## Problem

```text
[2, 3, -2, 4]      →  6   ([2, 3])
[-2, 3, -4]        →  24  (whole array; two negatives flip to positive)
[-2, -3, -4]       →  12  ([-3, -4]; skip the first to align signs)
[-2, 0, -1]        →  0   (zero resets the chain)
```

A candidate writes the obvious "Kadane with `*` instead of `+`":

```csharp
int curMax = nums[0], best = nums[0];
for (int i = 1; i < n; i++)
{
    curMax = Math.Max(nums[i], curMax * nums[i]);
    best = Math.Max(best, curMax);
}
```

This is wrong on `[-2, 3, -4]`. Walk through what breaks, then fix it.

## Clarifying Questions

- Empty input — throw or return `0`?
- Are values bounded? Long products may exceed `int` range.
- Single-element subarray allowed? (Yes per standard formulation.)
- Zero in the array resets the chain — confirm that's expected behaviour.

## Solution

Track the running max **and** the running min — because a negative value flips the relationship.

```csharp
public static int MaxProductSubarray(ReadOnlySpan<int> nums)
{
    int best = nums[0];
    int curMax = nums[0];
    int curMin = nums[0];

    for (int i = 1; i < nums.Length; i++)
    {
        int x = nums[i];

        // The next max is one of: start fresh (x), or extend either chain through x.
        int candidateMax = Math.Max(x, Math.Max(curMax * x, curMin * x));
        int candidateMin = Math.Min(x, Math.Min(curMax * x, curMin * x));

        curMax = candidateMax;
        curMin = candidateMin;

        if (curMax > best) best = curMax;
    }
    return best;
}
```

## Walkthrough

The Kadane adaptation breaks because **multiplication isn't monotonic** the way addition is. With sums, "extending the previous best" always increases or decreases monotonically. With products, a negative input *swaps* max and min — what was the maximum becomes a candidate for the minimum, and vice versa.

Trace the wrong solution on `[-2, 3, -4]`:

```text
i=0: curMax = -2, best = -2
i=1: curMax = max(3, -2*3=-6) = 3, best = 3       ← already wrong; should consider -6 stays as candidate min
i=2: curMax = max(-4, 3*-4=-12) = -4, best = 3
```

Returns 3. Correct answer is 24 (the whole array).

The fix is to also track the running *min*:

```text
i=0: curMax = -2, curMin = -2, best = -2
i=1: x=3:
       cands = {3, -2*3=-6, -2*3=-6} = {3, -6, -6}
       curMax = 3, curMin = -6
       best = 3
i=2: x=-4:
       cands = {-4, 3*-4=-12, -6*-4=24}
       curMax = max = 24
       curMin = min = -12
       best = 24
```

The intuition: when you multiply by a negative, today's *minimum* might be tomorrow's *maximum*. So you need both alive at every step.

**The "zero" reset.** Multiplying by zero zeros both `curMax` and `curMin`. The next non-zero element starts fresh because `max(x, 0*x, 0*x) = max(x, 0, 0) = x` (when `x` is positive). Effectively `0` partitions the array — the algorithm finds the best subarray *across* the partition by starting over.

```text
[-2, 0, -1]:
  i=0: curMax = -2, curMin = -2, best = -2
  i=1: x=0:
       cands_max = {0, -2*0=0, -2*0=0} = {0, 0, 0}
       curMax = 0, curMin = 0
       best = max(-2, 0) = 0
  i=2: x=-1:
       cands = {-1, 0*-1=0, 0*-1=0}
       curMax = 0, curMin = -1
       best = 0
```

**Why O(n) holds.** Each iteration is constant work — three multiplications and three comparisons. Total: O(n) time, O(1) extra space.

## Tradeoffs

- **Two state variables vs one** — small constant overhead, fundamentally same algorithm class as Kadane's.
- **Long accumulator?** For inputs that could overflow `int` after a few multiplications, use `long`. The kata's `int`-bounded test inputs don't risk overflow.
- **Brute force baseline** — O(n²) double loop, useful as test oracle but unusable beyond ~10⁴ elements.
- **Divide-and-conquer alternative** exists but is harder to write and offers no big-O improvement.

## Alternatives

1. **Track logs and use Kadane's on sums.** `log(product) = sum of logs`. But: zeros and negatives break this — you'd need to handle sign flips and zero-resets specially. More complex than the direct approach.
2. **Prefix products.** Compute `prefix[i] = product(nums[0..i])`. Then max product subarray = `max(prefix[j] / prefix[i-1])` for `i ≤ j`. Division is messy with integer overflow and zeros. Skip.
3. **Sliding window with sign tracking.** Walk the array, tracking the index of the most recent zero and the most recent first-negative. Closed form for the max product of any segment. Equivalent in complexity, harder to verify.

## Follow-up Questions

- What changes if the problem asks for *minimum* product subarray? (Flip max/min everywhere.)
- Modify it to find the *length* of the max-product subarray, not just the value.
- What if the input is `long` and products can overflow? Where do you saturate?
- For circular arrays (subarray can wrap), what changes?
- Why does maintaining only `curMax` (without `curMin`) fail, mathematically?

## Common Mistakes

- Adapting Kadane's directly with `*` — fails on negative-pair inputs.
- Initialising `curMax = curMin = 1` and starting from `i = 0` — wrong on single-element negative arrays. Initialise from `nums[0]` and start at `i = 1`.
- Forgetting the `Math.Max(x, ...)` "start fresh" arm — fails after a zero (where extending gives 0, but starting fresh gives `x`).
- Not handling overflow in test oracles — products of small numbers reach `int.MaxValue` quickly.
- Returning `curMax` instead of `best` — `curMax` is the running value, `best` is the global maximum.
