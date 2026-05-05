using Solution;
using Xunit;

namespace Tests;

public class KadaneTests
{
    [Fact]
    public void Classic_mixed_array()
    {
        // -2, 1, -3, 4, -1, 2, 1, -5, 4   →  best subarray = [4,-1,2,1] = 6
        int[] arr = { -2, 1, -3, 4, -1, 2, 1, -5, 4 };
        Assert.Equal(6, Kadane.MaxSubarraySum(arr));
    }

    [Fact]
    public void Single_element_returns_that_element()
    {
        Assert.Equal(7, Kadane.MaxSubarraySum(new[] { 7 }));
        Assert.Equal(-3, Kadane.MaxSubarraySum(new[] { -3 }));
    }

    [Fact]
    public void All_negative_returns_the_largest_single_element()
    {
        // The classic trap: an "initialise best=0" implementation returns 0,
        // but the empty subarray isn't allowed in this formulation.
        int[] arr = { -8, -3, -6, -2, -5, -4 };
        Assert.Equal(-2, Kadane.MaxSubarraySum(arr));
    }

    [Fact]
    public void All_positive_returns_total_sum()
    {
        int[] arr = { 1, 2, 3, 4, 5 };
        Assert.Equal(15, Kadane.MaxSubarraySum(arr));
    }

    [Fact]
    public void Bounds_match_brute_force_on_classic_input()
    {
        int[] arr = { -2, 1, -3, 4, -1, 2, 1, -5, 4 };
        var (sum, start, end) = Kadane.MaxSubarrayWithBounds(arr);
        Assert.Equal(6, sum);
        Assert.Equal(3, start);
        Assert.Equal(6, end);
        // Verify by re-summing the slice
        int verify = 0;
        for (int i = start; i <= end; i++) verify += arr[i];
        Assert.Equal(sum, verify);
    }

    [Fact]
    public void Bounds_for_single_max_negative_pick_one_index()
    {
        int[] arr = { -5, -1, -8 };
        var (sum, start, end) = Kadane.MaxSubarrayWithBounds(arr);
        Assert.Equal(-1, sum);
        Assert.Equal(1, start);
        Assert.Equal(1, end);
    }

    [Fact]
    public void Naive_and_kadane_agree_on_random_arrays()
    {
        var rng = new Random(42);
        for (int trial = 0; trial < 50; trial++)
        {
            var len = rng.Next(1, 30);
            var arr = new int[len];
            for (int i = 0; i < len; i++) arr[i] = rng.Next(-50, 50);

            var fast = Kadane.MaxSubarraySum(arr);
            var slow = Kadane.MaxSubarraySumNaive(arr);
            Assert.Equal(slow, fast);
        }
    }

    [Fact]
    public void Empty_input_throws()
    {
        Assert.Throws<ArgumentException>(() => Kadane.MaxSubarraySum(Array.Empty<int>()));
    }
}
