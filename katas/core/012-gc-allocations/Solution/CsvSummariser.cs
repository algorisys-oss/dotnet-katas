using System.Buffers;

namespace Solution;

public static class CsvSummariser
{
    // Broken — every call allocates:
    //  - lines: string[N] of N (LOH if N > ~10,600 on 64-bit because string[] header + 8*N bytes)
    //  - per row: string.Split returns string[] of column count
    //  - new substring per parse
    public static long SumColumnBroken(string csv, int columnIndex)
    {
        long total = 0;
        var lines = csv.Split('\n');
        foreach (var line in lines)
        {
            if (line.Length == 0) continue;
            var parts = line.Split(',');
            total += int.Parse(parts[columnIndex]);
        }
        return total;
    }

    // Fast — zero allocations per row, no LOH risk:
    //  - line splitter walks the source as ReadOnlySpan<char>
    //  - column extraction is a slice, not a copy
    //  - int.Parse(ReadOnlySpan<char>) doesn't allocate
    public static long SumColumnFast(string csv, int columnIndex)
    {
        long total = 0;
        ReadOnlySpan<char> remaining = csv.AsSpan();
        while (!remaining.IsEmpty)
        {
            int newline = remaining.IndexOf('\n');
            ReadOnlySpan<char> line = newline < 0 ? remaining : remaining[..newline];
            remaining = newline < 0 ? ReadOnlySpan<char>.Empty : remaining[(newline + 1)..];

            if (line.IsEmpty) continue;

            int seen = 0;
            while (!line.IsEmpty)
            {
                int comma = line.IndexOf(',');
                ReadOnlySpan<char> col = comma < 0 ? line : line[..comma];
                if (seen == columnIndex)
                {
                    total += int.Parse(col);
                    break;
                }
                seen++;
                line = comma < 0 ? ReadOnlySpan<char>.Empty : line[(comma + 1)..];
            }
        }
        return total;
    }

    // Pooled — for transformations that genuinely need a buffer (not just summing).
    // ArrayPool<T>.Shared rents from a per-thread pool; arrays >= 1MB go to a global pool.
    public static int CountLinesUsingPool(string csv)
    {
        int count = 0;
        char[] rented = ArrayPool<char>.Shared.Rent(4096);
        try
        {
            ReadOnlySpan<char> remaining = csv.AsSpan();
            while (!remaining.IsEmpty)
            {
                int newline = remaining.IndexOf('\n');
                if (newline < 0) { if (!remaining.IsEmpty) count++; break; }
                count++;
                remaining = remaining[(newline + 1)..];
            }
            return count;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented);   // always return, even on throw
        }
    }
}
