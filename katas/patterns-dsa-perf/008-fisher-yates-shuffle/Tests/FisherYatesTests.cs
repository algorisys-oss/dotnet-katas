using Solution;
using Xunit;

namespace Tests;

public class FisherYatesTests
{
    [Fact]
    public void Shuffle_preserves_multiset_of_elements()
    {
        var arr = Enumerable.Range(0, 100).ToArray();
        FisherYates.Shuffle(arr, new Random(1));
        Array.Sort(arr);
        Assert.Equal(Enumerable.Range(0, 100).ToArray(), arr);
    }

    [Fact]
    public void Shuffle_is_deterministic_for_a_seeded_rng()
    {
        var a = Enumerable.Range(0, 10).ToArray();
        var b = Enumerable.Range(0, 10).ToArray();
        FisherYates.Shuffle(a, new Random(42));
        FisherYates.Shuffle(b, new Random(42));
        Assert.Equal(a, b);
    }

    [Fact]
    public void Empty_and_single_element_are_no_ops()
    {
        var empty = Array.Empty<int>();
        FisherYates.Shuffle(empty, new Random(0));
        Assert.Empty(empty);

        var one = new[] { 99 };
        FisherYates.Shuffle(one, new Random(0));
        Assert.Equal(new[] { 99 }, one);
    }

    [Fact]
    public void Distribution_is_approximately_uniform_over_many_trials()
    {
        // For n=4 there are 4! = 24 permutations.
        // Run 24,000 trials → each permutation should appear about 1000 times.
        // We assert each appears between 700 and 1300 — wide enough to avoid flakiness.
        var counts = new Dictionary<string, int>();
        var rng = new Random(7);
        for (int t = 0; t < 24_000; t++)
        {
            var arr = new[] { 0, 1, 2, 3 };
            FisherYates.Shuffle(arr, rng);
            var key = string.Concat(arr);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        Assert.Equal(24, counts.Count);
        foreach (var (perm, n) in counts)
        {
            Assert.InRange(n, 700, 1300);
        }
    }

    [Fact]
    public void Biased_shuffle_does_NOT_produce_uniform_distribution()
    {
        // Classic bias: out of 27 paths through the loop, only some land on each
        // permutation evenly. The fixed-position fingerprint is non-uniform.
        var counts = new Dictionary<string, int>();
        var rng = new Random(13);
        for (int t = 0; t < 24_000; t++)
        {
            var arr = new[] { 0, 1, 2, 3 };
            FisherYates.BiasedShuffle(arr, rng);
            var key = string.Concat(arr);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        // The biased shuffle still hits all 24 permutations, but at least one is
        // dramatically over- or under-represented. Assert max/min ratio > 1.4.
        var values = counts.Values.ToList();
        var max = values.Max();
        var min = values.Min();
        Assert.True(max / (double)min > 1.4,
            $"Biased shuffle should be non-uniform; got min={min}, max={max}");
    }

    [Fact]
    public void CopyShuffled_does_not_mutate_the_original()
    {
        var src = new List<int> { 1, 2, 3, 4, 5 };
        var copy = FisherYates.CopyShuffled(src, new Random(1));
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, src);
        Assert.Equal(5, copy.Length);
    }
}
