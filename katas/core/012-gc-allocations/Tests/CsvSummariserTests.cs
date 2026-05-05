using Solution;
using Xunit;

namespace Tests;

public class CsvSummariserTests
{
    [Fact]
    public void Both_methods_agree_on_a_small_input()
    {
        var csv = "1,2,10\n2,3,20\n3,5,30";
        Assert.Equal(10, CsvSummariser.SumColumnBroken(csv, 1));   // col 1: 2+3+5
        Assert.Equal(10, CsvSummariser.SumColumnFast(csv, 1));
    }

    [Fact]
    public void Both_methods_agree_with_header_skipped()
    {
        var csv = "1,2\n3,4\n5,6";
        Assert.Equal(9, CsvSummariser.SumColumnBroken(csv, 0));
        Assert.Equal(9, CsvSummariser.SumColumnFast(csv, 0));
        Assert.Equal(12, CsvSummariser.SumColumnFast(csv, 1));
    }

    [Fact]
    public void Empty_csv_returns_zero()
    {
        Assert.Equal(0, CsvSummariser.SumColumnFast("", 0));
        Assert.Equal(0, CsvSummariser.SumColumnFast("\n\n\n", 0));
    }

    [Fact]
    public void Trailing_newline_handled()
    {
        var csv = "1\n2\n3\n";
        Assert.Equal(6, CsvSummariser.SumColumnFast(csv, 0));
    }

    [Fact]
    public void Fast_method_allocates_dramatically_less_than_broken()
    {
        // Build a CSV with 12,000 rows — the broken version's lines[] array
        // alone is 12,000 * 8 + header ≈ 96 KB on 64-bit, which lands on LOH.
        var rows = Enumerable.Range(1, 12_000).Select(i => $"{i},42").ToArray();
        var csv = string.Join('\n', rows);

        // Warm up the JIT and allocator path
        _ = CsvSummariser.SumColumnFast(csv, 0);
        _ = CsvSummariser.SumColumnBroken(csv, 0);

        var beforeBroken = GC.GetAllocatedBytesForCurrentThread();
        var sumBroken = CsvSummariser.SumColumnBroken(csv, 0);
        var brokenAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeBroken;

        var beforeFast = GC.GetAllocatedBytesForCurrentThread();
        var sumFast = CsvSummariser.SumColumnFast(csv, 0);
        var fastAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeFast;

        Assert.Equal(sumBroken, sumFast);
        // Fast version should allocate at most a few KB; broken version allocates hundreds of KB.
        Assert.True(fastAlloc < 10_000, $"fast allocated {fastAlloc} bytes (expected < 10 KB)");
        Assert.True(brokenAlloc > 100_000, $"broken allocated {brokenAlloc} bytes (expected > 100 KB)");
        Assert.True(brokenAlloc > fastAlloc * 10, $"broken={brokenAlloc} fast={fastAlloc}");
    }

    [Fact]
    public void CountLines_pooled_returns_correct_count()
    {
        Assert.Equal(3, CsvSummariser.CountLinesUsingPool("a\nb\nc"));
        Assert.Equal(3, CsvSummariser.CountLinesUsingPool("a\nb\nc\n"));
        Assert.Equal(0, CsvSummariser.CountLinesUsingPool(""));
    }
}
