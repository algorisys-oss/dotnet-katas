namespace Solution;

public static class QueryEngine
{
    public static IEnumerable<int> EvensOver(IEnumerable<int> source, int threshold) =>
        source.Where(x => x % 2 == 0 && x > threshold);

    public static int EnumerateCount(IEnumerable<int> source, Counter counter)
    {
        return source.Where(x => { counter.Bump(); return true; }).Count();
    }

    public static List<Func<int>> BrokenForLoopClosures(int n)
    {
        var thunks = new List<Func<int>>();
        for (int i = 0; i < n; i++)
        {
            var local = i;
            thunks.Add(() => local);
        }
        return thunks;
    }

    public static List<Func<int>> CapturedByForeach(int n)
    {
        var nums = Enumerable.Range(0, n).ToList();
        var thunks = new List<Func<int>>();
        foreach (var x in nums)
        {
            thunks.Add(() => x);
        }
        return thunks;
    }

    public static IReadOnlyList<int> Materialize(IEnumerable<int> source) => source.ToList();
}

public sealed class Counter
{
    public int Calls { get; private set; }
    public void Bump() => Calls++;
}
