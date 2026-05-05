namespace Solution;

public static class PairSum
{
    public static (int A, int B)? FindPairHash(ReadOnlySpan<int> nums, int target)
    {
        var seen = new HashSet<int>();
        for (int i = 0; i < nums.Length; i++)
        {
            int complement = target - nums[i];
            if (seen.Contains(complement)) return (complement, nums[i]);
            seen.Add(nums[i]);
        }
        return null;
    }

    public static (int A, int B)? FindPairTwoPointer(ReadOnlySpan<int> sortedNums, int target)
    {
        int lo = 0;
        int hi = sortedNums.Length - 1;
        while (lo < hi)
        {
            int sum = sortedNums[lo] + sortedNums[hi];
            if (sum == target) return (sortedNums[lo], sortedNums[hi]);
            if (sum < target) lo++;
            else              hi--;
        }
        return null;
    }

    public static List<(int A, int B)> FindAllPairsHash(ReadOnlySpan<int> nums, int target)
    {
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < nums.Length; i++)
            counts[nums[i]] = counts.GetValueOrDefault(nums[i]) + 1;

        var result = new List<(int, int)>();
        var seen = new HashSet<int>();
        foreach (var n in counts.Keys)
        {
            int c = target - n;
            if (seen.Contains(n) || seen.Contains(c)) continue;
            if (n == c)
            {
                if (counts[n] >= 2) result.Add((n, c));
            }
            else if (counts.ContainsKey(c))
            {
                result.Add((n, c));
            }
            seen.Add(n);
        }
        return result;
    }
}
