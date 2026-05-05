namespace Solution;

public static class Kadane
{
    public static int MaxSubarraySum(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) throw new ArgumentException("nums must not be empty", nameof(nums));

        int best = nums[0];
        int running = nums[0];
        for (int i = 1; i < nums.Length; i++)
        {
            running = Math.Max(nums[i], running + nums[i]);
            best = Math.Max(best, running);
        }
        return best;
    }

    public static (int Sum, int Start, int End) MaxSubarrayWithBounds(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) throw new ArgumentException("nums must not be empty", nameof(nums));

        int best = nums[0];
        int running = nums[0];
        int start = 0;
        int end = 0;
        int candidateStart = 0;

        for (int i = 1; i < nums.Length; i++)
        {
            if (nums[i] > running + nums[i])
            {
                running = nums[i];
                candidateStart = i;
            }
            else
            {
                running += nums[i];
            }

            if (running > best)
            {
                best = running;
                start = candidateStart;
                end = i;
            }
        }

        return (best, start, end);
    }

    public static int MaxSubarraySumNaive(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) throw new ArgumentException("nums must not be empty", nameof(nums));

        int best = nums[0];
        for (int i = 0; i < nums.Length; i++)
        {
            int sum = 0;
            for (int j = i; j < nums.Length; j++)
            {
                sum += nums[j];
                if (sum > best) best = sum;
            }
        }
        return best;
    }
}
