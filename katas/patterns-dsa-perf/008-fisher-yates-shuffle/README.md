---
id: patterns-dsa-perf/008-fisher-yates-shuffle
title: "Implement Fisher-Yates shuffle and explain why the obvious off-by-one variant produces biased output"
topic: patterns-dsa-perf
subtopic: arrays
difficulty: mid
companies: []
tags: [array, shuffle, randomness, bias]
estimated_minutes: 15
---

## Problem

Most candidates write this:

```csharp
void Shuffle<T>(IList<T> list)
{
    var rng = new Random();
    for (int i = 0; i < list.Count; i++)
    {
        int j = rng.Next(0, list.Count);   // [0, n) — any index
        (list[i], list[j]) = (list[j], list[i]);
    }
}
```

It produces every permutation eventually. But sample it 24,000 times on `[0,1,2,3]` and the 24 permutations come out *unevenly* — some appear ~1300 times, others ~700. Why? Fix it.

## Clarifying Questions

- Is the shuffle uniform required, or "random enough"? Card games and sampling demand uniform.
- Mutate in place or return a copy?
- Is the RNG seedable? Tests need determinism.
- Cryptographic randomness needed? `Random` is not suitable for security.

## Solution

```csharp
public static void Shuffle<T>(IList<T> list, Random rng)
{
    for (int i = list.Count - 1; i > 0; i--)
    {
        int j = rng.Next(0, i + 1);             // [0, i] — pick from unshuffled prefix
        (list[i], list[j]) = (list[j], list[i]);
    }
}
```

Two changes from the buggy version: iterate from the end down, and pick `j` from `[0, i]` (inclusive of `i`), not `[0, n)`.

## Walkthrough

The correct algorithm has a clean invariant: after iteration `k` (counting from the end), positions `[k+1 .. n-1]` are the final shuffled suffix; positions `[0 .. k]` are still the unshuffled prefix. Each iteration picks one element from the unshuffled prefix and swaps it into position `k`.

```text
i = n-1: pick j ∈ [0, n-1],   swap to position n-1
i = n-2: pick j ∈ [0, n-2],   swap to position n-2
...
i = 1:   pick j ∈ [0, 1],     swap to position 1
i = 0: skip (only one position remains)
```

Total path count: `n!`. Each of the `n!` permutations is reached by exactly one path.

**Why the buggy version is biased.** It samples `n` choices uniformly from `[0, n)`. Total path count: `n^n`. But there are only `n!` permutations. Since `n^n` is *not* divisible by `n!` for `n ≥ 3`, the paths cannot map evenly onto permutations.

For `n = 3`: `n^n = 27`, `n! = 6`. `27 / 6 = 4.5` — not an integer. So at least one permutation gets 4 paths and another gets 5, locked in by arithmetic.

```text
For n=3, expected count per permutation = 27 / 6 = 4.5
Actual distribution (if you enumerate all 27 paths):

[0,1,2]  4
[0,2,1]  4
[1,0,2]  5
[1,2,0]  5
[2,0,1]  4
[2,1,0]  5

Ratio max/min = 5/4 = 1.25  → biased
```

That's the smoking gun: the paths-to-permutations counting argument doesn't depend on the RNG quality. Even with a perfectly uniform `Random.Next`, the algorithm's structure forbids uniform output.

The kata's `Distribution_is_approximately_uniform_over_many_trials` test confirms the correct version: 24,000 trials over `[0,1,2,3]` give each of the 24 permutations between 700 and 1300 hits — well within sampling noise of the expected 1000.

The `Biased_shuffle` test takes the same input and asserts that `max/min > 1.4`. The arithmetic guarantees this for `n=4` (paths = 256, permutations = 24, 256/24 = 10.67 → some permutations must get 10 paths, others 11+).

## Tradeoffs

- **Fisher-Yates is the textbook answer.** O(n) time, O(1) space, in-place. Use it.
- **Linq `OrderBy(_ => Guid.NewGuid())`** is a famous "shuffle" idiom. It's biased and slow — sorting is O(n log n), and the Guid keys correlate weakly with each other across calls. Avoid.
- **`Random` is not thread-safe** before .NET 6. Each thread should have its own instance, seeded from `Random.Shared`. .NET 6+ added `Random.Shared` which is thread-safe internally.
- **`RandomNumberGenerator.GetInt32` (cryptographic)** is suitable for shuffling decks in betting apps or sampling for security audits. Slower; use only when you need it.
- **In-place vs copy:** the shuffle mutates the input. If callers need the original, accept `IEnumerable<T>` and call `.ToArray()` first.

## Alternatives

1. **Reservoir sampling (Algorithm R)** — pick `k` elements from a stream of unknown length without storing the whole stream. Different problem; same family.
2. **Knuth shuffle (forward variant)** — same algorithm, iterates `i` from 0 to `n-1`, picks `j` from `[i, n)`. Equivalent and equally correct.
3. **`Random.Shared.Shuffle<T>(Span<T>)` (.NET 8+)** — built-in. Use it instead of rolling your own in production.

## Follow-up Questions

- For `n=2`, does the buggy version produce uniform output? (It does — 4 paths, 2 permutations, ratio = 1.) Why is `n=2` the exception?
- How would you shuffle a 10TB file that doesn't fit in memory?
- What's the bias direction in the buggy version? Are early-position elements over- or under-represented at their starting index?
- How would you test for bias without enumerating all `n!` permutations?
- Why does `Random.Next(0, n+1)` need the inclusive upper bound on the unshuffled prefix end?

## Common Mistakes

- The `[0, n)` range bug above. Most common interview wrong-answer.
- Using `OrderBy(_ => rng.Next())` — sorting with a non-comparable key is undefined behaviour, the result distribution is non-uniform.
- Sharing one `Random` across threads without locking — produces 0s or correlated outputs on .NET Framework.
- Re-creating `new Random()` inside a hot loop — same seed (system time) on close consecutive calls, near-identical outputs.
- Mutating the input when the caller didn't expect it. If your method name is `GetShuffled`, return a copy.
