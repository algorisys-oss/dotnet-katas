namespace Solution;

public static class BinarySearchKata
{
    public static int IndexOf(ReadOnlySpan<int> sorted, int target)
    {
        int lo = 0, hi = sorted.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;
            int v = sorted[mid];
            if (v == target) return mid;
            if (v < target) lo = mid + 1;
            else            hi = mid - 1;
        }
        return -1;
    }

    public static int LowerBound(ReadOnlySpan<int> sorted, int target)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (sorted[mid] < target) lo = mid + 1;
            else                      hi = mid;
        }
        return lo;
    }

    public static int UpperBound(ReadOnlySpan<int> sorted, int target)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (sorted[mid] <= target) lo = mid + 1;
            else                       hi = mid;
        }
        return lo;
    }

    // The classic overflow trap. Calling this on huge arrays (or with constructed
    // indexes that overflow) will misbehave when the JIT does the addition before sign extension.
    public static int IndexOf_Overflowing(ReadOnlySpan<int> sorted, int target)
    {
        int lo = 0, hi = sorted.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;       // ← (lo + hi) overflows int when both are large
            int v = sorted[mid];
            if (v == target) return mid;
            if (v < target) lo = mid + 1;
            else            hi = mid - 1;
        }
        return -1;
    }
}
