---
id: patterns-dsa-perf/013-majority-element-boyer-moore
title: "Find the element that appears more than n/2 times — in O(n) time and O(1) space"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: mid
companies: []
tags: [array, voting, boyer-moore, single-pass]
estimated_minutes: 15
---

## Problem

Given an `int[]` where one element appears strictly more than `n/2` times (the *majority element*), return it.

```text
[3, 3, 4, 2, 4, 4, 2, 4, 4]   →  4   (5 occurrences > 9/2)
[1, 2, 1, 1, 3]                →  1
[7]                            →  7
```

The obvious solutions:

```csharp
nums.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;   // O(n) time, O(k) space
Array.Sort(nums); return nums[n/2];                                    // O(n log n) time
```

The interview answer is **Boyer-Moore voting** — `O(n)` time, `O(1)` space. Implement it. Then explain what happens when the input has no majority.

## Clarifying Questions

- Is a majority *guaranteed* to exist? "Strict" version requires verification.
- "More than n/2" or "at least n/2"? Some formulations use ≥; the algorithm changes.
- What should we return when no majority exists? Null, throw, or a sentinel?
- Are negative or duplicate-tied values possible? (Doesn't matter for the algorithm.)

## Solution

```csharp
public static int FindMajority(ReadOnlySpan<int> nums)
{
    int candidate = 0;
    int count = 0;
    for (int i = 0; i < nums.Length; i++)
    {
        if (count == 0) candidate = nums[i];
        count += (nums[i] == candidate) ? 1 : -1;
    }
    return candidate;
}
```

Optional verification pass when "no majority" is possible:

```csharp
public static int? FindMajorityStrict(ReadOnlySpan<int> nums)
{
    if (nums.IsEmpty) return null;
    int cand = FindMajority(nums);
    int hits = 0;
    for (int i = 0; i < nums.Length; i++) if (nums[i] == cand) hits++;
    return hits > nums.Length / 2 ? cand : null;
}
```

## Walkthrough

The intuition: imagine each element as a *vote*. The majority element has more votes than all others combined. So if we *cancel* each non-majority vote against a majority vote, the majority survives.

The algorithm tracks a single candidate plus a counter:

```text
For each element x:
  if count == 0: candidate := x   (no current candidate; pick this one)
  if x == candidate: count++       (vote for current candidate)
  else:              count--       (vote against; mutual cancellation)
```

When `count` hits zero, both factions have cancelled out — the next element becomes the new candidate.

Trace `[3, 3, 4, 2, 4, 4, 2, 4, 4]`:

```text
                   cand   count
init                _       0
3   →   pick 3       3       1
3   →   match        3       2
4   →   miss         3       1
2   →   miss         3       0
4   →   pick 4       4       1
4   →   match        4       2
2   →   miss         4       1
4   →   match        4       2
4   →   match        4       3
                   ──────────────
                   answer: 4
```

**Why it works.** Mathematical proof sketch: pair off each majority vote with a non-majority vote. After all pairings, since majority has strictly more than n/2 votes, at least one majority vote remains unpaired. The unpaired votes are what `count` tracks. So the surviving candidate must be the majority.

**The "no majority" case.** If no element exceeds n/2, the algorithm still returns *something* — usually one of the most frequent elements, but not guaranteed to be the most frequent. So the strict version must verify with a second pass.

```text
[1, 2, 3]:
  cand=1 count=1 (after 1)
  cand=1 count=0 (after 2)
  cand=3 count=1 (after 3)
  
Returns 3 — but no majority exists.
Verification: 3 appears 1 time, 1 ≤ n/2 = 1. Reject.
```

## Tradeoffs

- **Boyer-Moore is the textbook answer for "majority exists" guarantees.** Two-pass version (with verification) handles the "may not exist" case at the same big-O.
- **Dictionary counting** is O(n) time, O(k) space where k = distinct values. Easier to read; useful when you also want the top-k or the full distribution.
- **Sort and pick the middle** is O(n log n) time, O(1) extra space (in-place sort) but mutates the input. Only appropriate when sorting was already required.
- **Bitwise voting (32-pass)** generalises to non-numeric types but is overkill for the standard problem.

## Alternatives

1. **`MoreThan(n/k)` generalisation.** Return all elements appearing more than `n/k` times. Boyer-Moore extends to track `k-1` candidates with `k-1` counters. For `k=3`, two candidates and two counters.
2. **Streaming with a heap.** For top-k frequent in a stream where exact counts aren't critical, use Misra-Gries or count-min sketch. Approximate, sub-linear space.
3. **Sort + linear scan.** Trivially correct, but `O(n log n)`. The interview answer would only be "I'd sort" if you'd never seen Boyer-Moore.

## Follow-up Questions

- Why does the algorithm work for "more than n/2" but break for "at least n/2"?
- Generalise to "appears more than n/3 times" — what's the algorithm?
- Prove correctness more formally — what's the invariant maintained at each step?
- Could you adapt this to a streaming setting where `n` isn't known until the end?
- For non-`int` types (`string`, custom class), what changes? (Equality semantics matter.)

## Common Mistakes

- Forgetting the verification pass when the spec doesn't guarantee a majority. Returning a non-majority answer silently.
- Using `>=` in `count > nums.Length / 2` — for `[1, 1, 2, 2]`, count of 1 is 2 = n/2, not majority.
- Allocating a `Dictionary` "to be safe" — wastes the algorithm's space win.
- Initialising `count = 0` with `candidate = nums[0]` and skipping the `count == 0` branch — works but obscures the algorithm.
- Returning the element with the highest count rather than the majority. They're not the same when no majority exists.
