---
id: patterns-dsa-perf/007-kadane-max-subarray
title: "Find the contiguous subarray with the largest sum — and explain why best=0 is wrong"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: mid
companies: []
tags: [array, dynamic-programming, subarray, kadane]
estimated_minutes: 20
---

## Problem

Given a non-empty `int[]`, return the largest sum among all contiguous subarrays.

```csharp
[-2, 1, -3, 4, -1, 2, 1, -5, 4]   →  6   (the slice [4, -1, 2, 1])
[7]                                →  7
[-8, -3, -6, -2, -5, -4]           →  -2  (← the trap)
```

Most candidates write the O(n²) brute force, then "optimise" to O(n) with Kadane's. The trap: reading "the largest sum" too literally and initialising `best = 0`. What does that get wrong, and why does Kadane's avoid it?

Bonus: also return the start/end indices of the winning subarray.

## Clarifying Questions

- Can the array be empty? If yes, what should `MaxSum([])` return — 0, throw, or `int.MinValue`?
- Are values bounded? If sums could overflow `int`, switch to `long` accumulator.
- Do you need only the sum, or also the indices? Tracking bounds is a different inner loop.
- Multiple subarrays tie for the max — return any one, or all?

## Solution

```csharp
public static int MaxSubarraySum(ReadOnlySpan<int> nums)
{
    if (nums.IsEmpty) throw new ArgumentException("nums must not be empty");

    int best = nums[0];
    int running = nums[0];
    for (int i = 1; i < nums.Length; i++)
    {
        running = Math.Max(nums[i], running + nums[i]);
        best = Math.Max(best, running);
    }
    return best;
}
```

The key invariant: `running` is "max sum of a subarray *ending at index i*". At each step, decide whether to extend the previous subarray (`running + nums[i]`) or start a new one at `i` (`nums[i]`). `best` tracks the answer over the whole walk.

For bounds, track the candidate start index when you reset:

```csharp
if (nums[i] > running + nums[i])
{
    running = nums[i];
    candidateStart = i;
}
else
{
    running += nums[i];
}
if (running > best) { best = running; start = candidateStart; end = i; }
```

## Walkthrough

**Why initialising `best = 0` is wrong.** If every element is negative, the maximum *non-empty* contiguous sum is the largest (least negative) single element. With `best = 0`, you'd return `0` — implying the empty subarray, which the problem disallows. This is the canonical follow-up question that separates candidates who memorised the algorithm from ones who understand it.

The fix is initialising `best = running = nums[0]` and starting the loop at `i = 1`. That guarantees at least one element is "in" the answer.

**Why Kadane's works.** The recurrence:

```text
running[i] = max(nums[i], running[i-1] + nums[i])
best[i]    = max(best[i-1], running[i])
```

Two observations:

1. `running[i]` only depends on `running[i-1]` — collapse the array of `running[]` to a single int.
2. `best[i]` similarly only depends on `best[i-1]` — same collapse.

Result: O(n) time, O(1) space.

**The "should I extend or restart?" decision.** It's equivalent to "is `running` so negative that adding `nums[i]` is worse than starting over with just `nums[i]`?" That happens iff `running < 0`. So an alternative inner loop:

```csharp
if (running < 0) running = nums[i];
else             running += nums[i];
```

Same algorithm, slightly different framing. The `Math.Max` form is cleaner and equally fast.

**Brute-force baseline.** For sanity, compare Kadane's against the O(n²) double loop on small random inputs. The naive version sums every (i, j) range and tracks the max:

```csharp
for (int i = 0; i < n; i++)
{
    int sum = 0;
    for (int j = i; j < n; j++)
    {
        sum += nums[j];
        if (sum > best) best = sum;
    }
}
```

That's the "compute sum of slice" cleverly: instead of `O(n³)` with a third inner loop summing `nums[i..j]`, we accumulate as we extend `j`. Worth understanding why the inner-inner loop disappears — it's the same telescoping that makes Kadane's possible.

```text
Best path traced through the classic input:
nums:     -2   1   -3    4   -1    2    1   -5    4
            
i=0: best=-2, running=-2
i=1: max(1, -2+1=-1) → running=1, best=1
i=2: max(-3, 1-3=-2) → running=-2, best=1
i=3: max(4, -2+4=2) → running=4, best=4         ← restart
i=4: max(-1, 4-1=3) → running=3, best=4
i=5: max(2, 3+2=5) → running=5, best=5
i=6: max(1, 5+1=6) → running=6, best=6          ← winner
i=7: max(-5, 6-5=1) → running=1, best=6
i=8: max(4, 1+4=5) → running=5, best=6
```

## Tradeoffs

- **Kadane's O(n) vs naive O(n²):** at n=1000 the difference is ~1ms vs ~1µs — irrelevant. At n=1M, naive is unusable. Use Kadane's by default; the brute force exists in your test suite as an oracle.
- **`Math.Max` vs explicit `if`:** identical IL after JIT inlining. Choose for readability.
- **`ReadOnlySpan<int>` vs `int[]`:** Span lets the same function work on `int[]`, `ArraySegment<int>`, and stackalloc'd buffers. No allocation cost.
- **Returning indices** doubles the bookkeeping but adds genuine value to the caller. Consider whether downstream code actually needs them.
- **`int` vs `long` accumulator:** if input values are 32-bit and N can be ~50k, the sum can exceed `int.MaxValue`. Switch to `long` if any doubt.

## Alternatives

1. **Divide-and-conquer.** O(n log n) — split, recursively compute max in left, right, and crossing-the-middle. Good for "explain a divide-and-conquer algorithm" questions but objectively worse than Kadane's here.
2. **Prefix sums.** Compute `prefix[i] = sum(nums[0..i])`. The max subarray sum is `max(prefix[j] - min(prefix[k] for k < j))`. O(n) time, but requires O(n) space for `prefix`. Useful when you need *multiple* range queries.
3. **Maximum product subarray** (variant). Track both max and min running products because a negative times a negative may flip to the largest.
4. **Sliding window with constraints.** If the problem adds "subarray length ≤ K", Kadane's stops working — needs a deque-based monotonic queue.

## Follow-up Questions

- What if the problem asked for the *minimum* subarray sum? (Symmetric — swap max/min.)
- Modify it for *circular* arrays (the subarray can wrap from end to start).
- The interviewer says "the array has 10 billion elements streamed from disk". What changes? (One pass, fixed memory — Kadane's is already streaming-friendly. Brute force is dead.)
- Why does this not generalise to "max sum subset" (non-contiguous)? Hint: that's just sum-of-positives.
- How do you parallelise this? (Block-decompose with prefix/suffix sums per block — combine blocks linearly.)

## Common Mistakes

- `best = 0` initialiser. Returns `0` for all-negative inputs.
- Resetting `running = 0` instead of `running = nums[i]`. Equivalent for some inputs, but breaks bounds-tracking.
- Off-by-one when tracking bounds: forgetting to update `start` when restarting, or updating `end` only on the restart-branch.
- Using `int` accumulator when sums can overflow `int`.
- Returning the slice itself rather than the sum — re-allocates when the caller didn't ask for it.
