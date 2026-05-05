using Solution;
using Xunit;

namespace Tests;

public class MajorityElementTests
{
    [Fact]
    public void Classic_majority_case()
    {
        int[] arr = { 3, 3, 4, 2, 4, 4, 2, 4, 4 };
        Assert.Equal(4, MajorityElement.FindMajority(arr));
    }

    [Fact]
    public void Single_element()
    {
        Assert.Equal(7, MajorityElement.FindMajority(new[] { 7 }));
    }

    [Fact]
    public void All_same()
    {
        int[] arr = { 5, 5, 5, 5 };
        Assert.Equal(5, MajorityElement.FindMajority(arr));
    }

    [Fact]
    public void Strict_returns_null_when_no_majority()
    {
        int[] arr = { 1, 2, 3 };
        Assert.Null(MajorityElement.FindMajorityStrict(arr));
    }

    [Fact]
    public void Strict_returns_value_when_majority_exists()
    {
        int[] arr = { 1, 2, 1, 1, 3 };
        Assert.Equal(1, MajorityElement.FindMajorityStrict(arr));
    }

    [Fact]
    public void Strict_handles_exactly_half()
    {
        int[] arr = { 1, 1, 2, 2 };
        // 1 appears 2 times, n/2 = 2; need > n/2, so no majority.
        Assert.Null(MajorityElement.FindMajorityStrict(arr));
    }

    [Fact]
    public void Boyer_moore_and_dictionary_agree_when_majority_exists()
    {
        var rng = new Random(42);
        for (int trial = 0; trial < 30; trial++)
        {
            int n = rng.Next(3, 50);
            int majority = rng.Next(0, 10);
            var arr = new List<int>();
            int majorityCount = n / 2 + 1 + rng.Next(0, n / 4);
            for (int i = 0; i < Math.Min(majorityCount, n); i++) arr.Add(majority);
            while (arr.Count < n) arr.Add(rng.Next(20, 30));
            arr = arr.OrderBy(_ => rng.Next()).ToList();

            var bm = MajorityElement.FindMajority(arr.ToArray());
            var dict = MajorityElement.FindByDictionary(arr.ToArray());
            Assert.Equal(majority, bm);
            Assert.Equal(majority, dict);
        }
    }
}
