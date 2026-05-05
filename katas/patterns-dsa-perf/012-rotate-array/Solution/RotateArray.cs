namespace Solution;

public static class RotateArray
{
    public static void RotateInPlace(int[] arr, int k)
    {
        int n = arr.Length;
        if (n <= 1) return;
        k = ((k % n) + n) % n;     // normalise negative or >n
        if (k == 0) return;

        Reverse(arr, 0, n - 1);
        Reverse(arr, 0, k - 1);
        Reverse(arr, k, n - 1);
    }

    private static void Reverse(int[] arr, int lo, int hi)
    {
        while (lo < hi)
        {
            (arr[lo], arr[hi]) = (arr[hi], arr[lo]);
            lo++; hi--;
        }
    }

    public static int[] RotateCopy(int[] arr, int k)
    {
        int n = arr.Length;
        if (n == 0) return Array.Empty<int>();
        k = ((k % n) + n) % n;

        var result = new int[n];
        Array.Copy(arr, n - k, result, 0, k);
        Array.Copy(arr, 0, result, k, n - k);
        return result;
    }

    // Naive — rotate one step at a time. O(n*k) time. Useful as test oracle.
    public static int[] RotateOneAtATime(int[] arr, int k)
    {
        int n = arr.Length;
        if (n == 0) return Array.Empty<int>();
        var copy = (int[])arr.Clone();
        k = ((k % n) + n) % n;
        for (int step = 0; step < k; step++)
        {
            int last = copy[n - 1];
            for (int i = n - 1; i > 0; i--) copy[i] = copy[i - 1];
            copy[0] = last;
        }
        return copy;
    }
}
