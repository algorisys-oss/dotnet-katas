using Solution;
using Xunit;

namespace Tests;

public class StringBuildingTests
{
    [Fact]
    public void ConcatLoop_and_StringBuilderLoop_produce_identical_output()
    {
        var rows = new[]
        {
            new[] { "1", "alex",  "1500" },
            new[] { "2", "priya", "750"  },
            new[] { "3", "bob",   "200"  },
        };

        var concatResult = StringBuilding.ConcatLoop(rows);
        var sbResult = StringBuilding.StringBuilderLoop(rows);

        Assert.Equal(concatResult, sbResult);
        Assert.Equal("1,alex,1500\n2,priya,750\n3,bob,200\n", sbResult);
    }

    [Fact]
    public void StringBuilder_handles_large_row_counts_without_blowup()
    {
        var rows = Enumerable.Range(0, 5000)
            .Select(i => new[] { i.ToString(), $"name-{i}", "100" })
            .ToArray();

        var result = StringBuilding.StringBuilderLoop(rows);

        // 5000 rows; each produces "i,name-i,100\n". Sample-check first and last.
        Assert.StartsWith("0,name-0,100\n", result);
        Assert.EndsWith("4999,name-4999,100\n", result);
    }

    [Fact]
    public void StringBuilder_allocates_dramatically_less_than_concat_loop_for_large_input()
    {
        var rows = Enumerable.Range(0, 2000)
            .Select(i => new[] { i.ToString(), $"name-{i}" })
            .ToArray();

        // Warm up.
        _ = StringBuilding.ConcatLoop(rows);
        _ = StringBuilding.StringBuilderLoop(rows);

        var beforeConcat = GC.GetAllocatedBytesForCurrentThread();
        _ = StringBuilding.ConcatLoop(rows);
        var concatAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeConcat;

        var beforeSb = GC.GetAllocatedBytesForCurrentThread();
        _ = StringBuilding.StringBuilderLoop(rows);
        var sbAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeSb;

        // Concat in a 2000-row loop allocates many MB of intermediate strings.
        // StringBuilder allocates roughly the final string size + a small overhead.
        Assert.True(concatAlloc > sbAlloc * 3,
            $"Expected concat to allocate >3× StringBuilder; concat={concatAlloc}, sb={sbAlloc}");
    }

    [Fact]
    public void Three_strings_concat_is_fine_no_StringBuilder_needed()
    {
        var s = StringBuilding.ThreeStringsConcat("hello", "to", "world");
        Assert.Equal("hello to world", s);
    }

    [Fact]
    public void Interpolation_is_appropriate_for_short_fixed_messages()
    {
        var s = StringBuilding.InterpolatedSmall("priya", 1234);
        Assert.Equal("User priya placed order 1234", s);
    }

    [Fact]
    public void Capacity_hint_does_not_change_output()
    {
        var rows = Enumerable.Range(0, 100)
            .Select(i => new[] { i.ToString(), "x" })
            .ToArray();

        var withHint = StringBuilding.StringBuilderWithCapacity(rows, approxBytes: 1024);
        var without = StringBuilding.StringBuilderLoop(rows);

        Assert.Equal(without, withHint);
    }
}
