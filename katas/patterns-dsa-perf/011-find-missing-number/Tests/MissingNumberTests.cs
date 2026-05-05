using Solution;
using Xunit;

namespace Tests;

public class MissingNumberTests
{
    [Fact]
    public void Single_missing_in_middle()
    {
        int[] arr = { 0, 1, 3 };
        Assert.Equal(2, MissingNumber.FindByXor(arr));
        Assert.Equal(2, MissingNumber.FindBySum(arr));
        Assert.Equal(2, MissingNumber.FindBySet(arr));
    }

    [Fact]
    public void Missing_at_start()
    {
        int[] arr = { 1, 2, 3 };
        Assert.Equal(0, MissingNumber.FindByXor(arr));
        Assert.Equal(0, MissingNumber.FindBySum(arr));
    }

    [Fact]
    public void Missing_at_end()
    {
        int[] arr = { 0, 1, 2, 3 };   // n=4 → range 0..4 → missing 4
        Assert.Equal(4, MissingNumber.FindByXor(arr));
        Assert.Equal(4, MissingNumber.FindBySum(arr));
    }

    [Fact]
    public void Empty_array_returns_zero()
    {
        Assert.Equal(0, MissingNumber.FindByXor(Array.Empty<int>()));
        Assert.Equal(0, MissingNumber.FindBySum(Array.Empty<int>()));
        Assert.Equal(0, MissingNumber.FindBySet(Array.Empty<int>()));
    }

    [Fact]
    public void All_three_methods_agree_on_random_inputs()
    {
        var rng = new Random(7);
        for (int trial = 0; trial < 30; trial++)
        {
            int n = rng.Next(1, 100);
            // Build [0..n] then drop one.
            var full = Enumerable.Range(0, n + 1).ToList();
            int drop = rng.Next(0, n + 1);
            full.RemoveAt(drop);
            var arr = full.OrderBy(_ => rng.Next()).ToArray();   // any order works

            int xor = MissingNumber.FindByXor(arr);
            int sum = MissingNumber.FindBySum(arr);
            int set = MissingNumber.FindBySet(arr);

            Assert.Equal(set, xor);
            Assert.Equal(set, sum);
        }
    }

    [Fact]
    public void Sum_method_handles_large_n_without_overflow()
    {
        // n = 100k → expected sum = 100k * 100001 / 2 ≈ 5e9, exceeds int.MaxValue.
        int n = 100_000;
        var arr = Enumerable.Range(0, n + 1).Where(i => i != 12345).ToArray();
        Assert.Equal(12345, MissingNumber.FindBySum(arr));
    }
}
