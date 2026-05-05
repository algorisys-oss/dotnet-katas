using Solution;
using Xunit;

namespace Tests;

public class CollectionsTests
{
    [Fact]
    public void Array_indexed_access_works_for_any_index_within_bounds()
    {
        var arr = new[] { 10, 20, 30, 40 };
        Assert.Equal(10, arr[0]);
        Assert.Equal(40, arr[3]);
        Assert.Equal(100, CollectionDemo.SumArray(arr));
    }

    [Fact]
    public void List_grows_dynamically()
    {
        var list = CollectionDemo.BuildList(100);
        Assert.Equal(100, list.Count);
        list.Add(42);
        Assert.Equal(101, list.Count);
    }

    [Fact]
    public void Dictionary_provides_constant_time_lookup()
    {
        var counts = CollectionDemo.CountWords(new[] { "alpha", "beta", "alpha", "gamma", "alpha" });
        Assert.Equal(3, counts["alpha"]);
        Assert.Equal(1, counts["beta"]);
        Assert.Equal(1, counts["gamma"]);
        Assert.False(counts.ContainsKey("missing"));
    }

    [Fact]
    public void Dictionary_throws_on_missing_key_index_access()
    {
        var counts = CollectionDemo.CountWords(new[] { "a" });
        Assert.Throws<KeyNotFoundException>(() => counts["missing"]);
    }

    [Fact]
    public void HashSet_drops_duplicates()
    {
        var distinct = CollectionDemo.Distinct(new[] { 1, 2, 2, 3, 3, 3, 4 });
        Assert.Equal(4, distinct.Count);
        Assert.Contains(1, distinct);
        Assert.DoesNotContain(99, distinct);
    }

    [Fact]
    public void HasDuplicate_uses_hashset_for_O1_check()
    {
        Assert.False(CollectionDemo.HasDuplicate(new[] { 1, 2, 3, 4, 5 }));
        Assert.True(CollectionDemo.HasDuplicate(new[] { 1, 2, 3, 2, 5 }));
    }

    [Fact]
    public void HashSet_intersect_pattern_is_O_a_plus_b()
    {
        var overlap = CollectionDemo.CountOverlap(
            new[] { 1, 2, 3, 4, 5 },
            new[] { 3, 4, 5, 6, 7 });
        Assert.Equal(3, overlap);
    }
}
