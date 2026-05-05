namespace Solution;

public static class MaxProduct
{
    public static int MaxProductSubarray(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) throw new ArgumentException("nums must not be empty", nameof(nums));

        int best = nums[0];
        int curMax = nums[0];
        int curMin = nums[0];

        for (int i = 1; i < nums.Length; i++)
        {
            int x = nums[i];

            // Track BOTH max and min. A negative input flips them.
            int candidateMax = Math.Max(x, Math.Max(curMax * x, curMin * x));
            int candidateMin = Math.Min(x, Math.Min(curMax * x, curMin * x));

            curMax = candidateMax;
            curMin = candidateMin;

            if (curMax > best) best = curMax;
        }
        return best;
    }

    // Naive O(n^2) for testing.
    public static int MaxProductSubarrayNaive(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) throw new ArgumentException("nums must not be empty", nameof(nums));
        int best = nums[0];
        for (int i = 0; i < nums.Length; i++)
        {
            long product = 1;
            for (int j = i; j < nums.Length; j++)
            {
                product *= nums[j];
                if (product > int.MaxValue) product = int.MaxValue;
                if (product < int.MinValue) product = int.MinValue;
                if ((int)product > best) best = (int)product;
            }
        }
        return best;
    }
}
