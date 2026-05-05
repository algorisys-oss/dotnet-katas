using Solution;
using Xunit;

namespace Tests;

public class MaxProductTests
{
    [Fact]
    public void Classic_with_negative_pair()
    {
        // [2, 3, -2, 4]: best is [2, 3] = 6
        int[] arr = { 2, 3, -2, 4 };
        Assert.Equal(6, MaxProduct.MaxProductSubarray(arr));
    }

    [Fact]
    public void Two_negatives_flip_to_positive_max()
    {
        // [-2, 3, -4]: best is whole array = -2 * 3 * -4 = 24
        int[] arr = { -2, 3, -4 };
        Assert.Equal(24, MaxProduct.MaxProductSubarray(arr));
    }

    [Fact]
    public void All_negatives_with_odd_count()
    {
        // [-2, -3, -4]: best is [-3, -4] = 12 (skip first to flip)
        int[] arr = { -2, -3, -4 };
        Assert.Equal(12, MaxProduct.MaxProductSubarray(arr));
    }

    [Fact]
    public void Zero_resets_the_running_state()
    {
        // [-2, 0, -1]: best is 0 (single zero element)
        int[] arr = { -2, 0, -1 };
        Assert.Equal(0, MaxProduct.MaxProductSubarray(arr));
    }

    [Fact]
    public void Single_negative()
    {
        Assert.Equal(-3, MaxProduct.MaxProductSubarray(new[] { -3 }));
    }

    [Fact]
    public void Single_positive()
    {
        Assert.Equal(7, MaxProduct.MaxProductSubarray(new[] { 7 }));
    }

    [Fact]
    public void All_positives_returns_total_product()
    {
        int[] arr = { 1, 2, 3, 4 };
        Assert.Equal(24, MaxProduct.MaxProductSubarray(arr));
    }

    [Fact]
    public void Naive_and_dp_agree_on_random_arrays()
    {
        var rng = new Random(11);
        for (int trial = 0; trial < 30; trial++)
        {
            int len = rng.Next(1, 12);
            var arr = new int[len];
            for (int i = 0; i < len; i++) arr[i] = rng.Next(-5, 6);
            var fast = MaxProduct.MaxProductSubarray(arr);
            var slow = MaxProduct.MaxProductSubarrayNaive(arr);
            Assert.Equal(slow, fast);
        }
    }
}
