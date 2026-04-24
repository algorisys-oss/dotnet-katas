namespace Solution;

public readonly record struct IntList(IReadOnlyList<int> Values)
{
    public static bool TryParse(string? s, IFormatProvider? _, out IntList value)
    {
        if (string.IsNullOrEmpty(s))
        {
            value = new IntList(Array.Empty<int>());
            return true;
        }

        var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ints = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out ints[i]))
            {
                value = default;
                return false;
            }
        }

        value = new IntList(ints);
        return true;
    }
}

public static class QueryBinding
{
    public static int[] BindRepeatedIds(IEnumerable<string> rawValues)
    {
        return rawValues
            .Where(v => int.TryParse(v, out _))
            .Select(int.Parse)
            .ToArray();
    }

    public static int[] BindCommaSeparatedIds(string? single)
    {
        if (IntList.TryParse(single, null, out var list))
            return list.Values.ToArray();
        return Array.Empty<int>();
    }

    public static int[] BindEither(IEnumerable<string> rawValues)
    {
        return rawValues
            .SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(v => int.TryParse(v, out _))
            .Select(int.Parse)
            .ToArray();
    }
}
