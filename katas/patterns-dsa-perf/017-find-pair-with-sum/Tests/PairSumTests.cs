using Solution;
using Xunit;

namespace Tests;

public class PairSumTests
{
    [Fact]
    public void Hash_finds_pair_in_unsorted()
    {
        int[] arr = { 8, 1, 5, 3, 7 };
        var pair = PairSum.FindPairHash(arr, 10);
        Assert.NotNull(pair);
        Assert.Equal(10, pair!.Value.A + pair.Value.B);
    }

    [Fact]
    public void Hash_returns_null_when_no_pair()
    {
        Assert.Null(PairSum.FindPairHash(new[] { 1, 2, 4 }, 100));
    }

    [Fact]
    public void Two_pointer_works_on_sorted()
    {
        int[] arr = { 1, 3, 5, 7, 8 };
        var pair = PairSum.FindPairTwoPointer(arr, 10);
        Assert.NotNull(pair);
        Assert.Equal(10, pair!.Value.A + pair.Value.B);
    }

    [Fact]
    public void Two_pointer_returns_null_when_no_pair()
    {
        int[] arr = { 1, 2, 3, 4 };
        Assert.Null(PairSum.FindPairTwoPointer(arr, 100));
    }

    [Fact]
    public void Same_value_twice_can_form_a_pair()
    {
        int[] arr = { 5, 5, 1 };
        var pair = PairSum.FindPairHash(arr, 10);
        Assert.NotNull(pair);
        Assert.Equal(5, pair!.Value.A);
        Assert.Equal(5, pair.Value.B);
    }

    [Fact]
    public void Find_all_distinct_pairs()
    {
        int[] arr = { 1, 5, 7, -1, 5, 3 };
        var pairs = PairSum.FindAllPairsHash(arr, 6);
        // Pairs (a,b) summing to 6: (1,5), (7,-1)
        var sets = pairs.Select(p => new HashSet<int> { p.A, p.B }).ToList();
        Assert.Contains(new HashSet<int> { 1, 5 }, sets);
        Assert.Contains(new HashSet<int> { 7, -1 }, sets);
        Assert.Equal(2, sets.Count);
    }

    [Fact]
    public void Find_all_pairs_with_duplicate_self_pair()
    {
        int[] arr = { 5, 5, 5 };
        var pairs = PairSum.FindAllPairsHash(arr, 10);
        Assert.Single(pairs);
        Assert.Equal((5, 5), pairs[0]);
    }
}
