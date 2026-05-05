namespace Solution;

public static class MajorityElement
{
    // Boyer-Moore voting algorithm. O(n) time, O(1) space.
    // Returns the majority candidate (>= n/2 occurrences), assuming one exists.
    public static int FindMajority(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) throw new ArgumentException("nums must not be empty", nameof(nums));

        int candidate = 0;
        int count = 0;
        for (int i = 0; i < nums.Length; i++)
        {
            if (count == 0) candidate = nums[i];
            count += (nums[i] == candidate) ? 1 : -1;
        }
        return candidate;
    }

    // Verifying pass — needed when the input may not contain a true majority.
    public static int? FindMajorityStrict(ReadOnlySpan<int> nums)
    {
        if (nums.IsEmpty) return null;
        int candidate = FindMajority(nums);
        int verify = 0;
        for (int i = 0; i < nums.Length; i++)
            if (nums[i] == candidate) verify++;
        return verify > nums.Length / 2 ? candidate : null;
    }

    // Naive baseline. O(n) time, O(k) space where k = distinct values.
    public static int FindByDictionary(ReadOnlySpan<int> nums)
    {
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < nums.Length; i++)
            counts[nums[i]] = counts.GetValueOrDefault(nums[i]) + 1;
        return counts.OrderByDescending(kv => kv.Value).First().Key;
    }
}
