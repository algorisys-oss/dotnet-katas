namespace Solution;

public static class CollectionDemo
{
    // Array — fixed size, contiguous memory, fastest indexed access.
    public static int SumArray(int[] arr)
    {
        int total = 0;
        for (int i = 0; i < arr.Length; i++) total += arr[i];
        return total;
    }

    // List<T> — backed by a growable T[]. O(1) Add amortised, O(1) [i] access.
    public static List<int> BuildList(int n)
    {
        var list = new List<int>();
        for (int i = 0; i < n; i++) list.Add(i);
        return list;
    }

    // Dictionary<TKey, TValue> — hash table. O(1) Add/Lookup amortised.
    public static Dictionary<string, int> CountWords(IEnumerable<string> words)
    {
        var counts = new Dictionary<string, int>();
        foreach (var w in words)
            counts[w] = counts.GetValueOrDefault(w) + 1;
        return counts;
    }

    // HashSet<T> — uniqueness check in O(1). Membership only, no count.
    public static HashSet<int> Distinct(IEnumerable<int> values) => new(values);

    public static bool HasDuplicate(IEnumerable<int> values)
    {
        var seen = new HashSet<int>();
        foreach (var v in values)
            if (!seen.Add(v)) return true;     // Add returns false if already present
        return false;
    }

    // Demonstrates the O(n) cost of List.Contains vs O(1) HashSet.Contains.
    public static int CountOverlap(IEnumerable<int> a, IEnumerable<int> b)
    {
        var setA = a.ToHashSet();
        return b.Count(x => setA.Contains(x));    // O(|b|) instead of O(|a|*|b|)
    }
}
