namespace Solution;

public static class FisherYates
{
    public static void Shuffle<T>(IList<T> list, Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // Biased version — picks j from [0, n) every time, including past indexes.
    public static void BiasedShuffle<T>(IList<T> list, Random rng)
    {
        int n = list.Count;
        for (int i = 0; i < n; i++)
        {
            int j = rng.Next(0, n);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    public static T[] CopyShuffled<T>(IEnumerable<T> source, Random rng)
    {
        var arr = source.ToArray();
        Shuffle(arr, rng);
        return arr;
    }
}
