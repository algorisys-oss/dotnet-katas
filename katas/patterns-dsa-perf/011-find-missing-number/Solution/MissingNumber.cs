namespace Solution;

public static class MissingNumber
{
    public static int FindByXor(ReadOnlySpan<int> nums)
    {
        int n = nums.Length;
        int xor = 0;
        for (int i = 0; i <= n; i++) xor ^= i;
        for (int i = 0; i < n; i++) xor ^= nums[i];
        return xor;
    }

    public static int FindBySum(ReadOnlySpan<int> nums)
    {
        long n = nums.Length;
        long expected = n * (n + 1) / 2;
        long actual = 0;
        for (int i = 0; i < n; i++) actual += nums[i];
        return (int)(expected - actual);
    }

    public static int FindBySet(ReadOnlySpan<int> nums)
    {
        int n = nums.Length;
        var set = new HashSet<int>();
        for (int i = 0; i < n; i++) set.Add(nums[i]);
        for (int i = 0; i <= n; i++)
            if (!set.Contains(i)) return i;
        return -1;
    }
}
