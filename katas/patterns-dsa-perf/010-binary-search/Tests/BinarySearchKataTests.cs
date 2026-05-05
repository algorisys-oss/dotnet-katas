using Solution;
using Xunit;

namespace Tests;

public class BinarySearchKataTests
{
    [Fact]
    public void Found_returns_index()
    {
        int[] arr = { 1, 3, 5, 7, 9, 11 };
        Assert.Equal(0, BinarySearchKata.IndexOf(arr, 1));
        Assert.Equal(2, BinarySearchKata.IndexOf(arr, 5));
        Assert.Equal(5, BinarySearchKata.IndexOf(arr, 11));
    }

    [Fact]
    public void Missing_returns_negative_one()
    {
        int[] arr = { 1, 3, 5, 7, 9 };
        Assert.Equal(-1, BinarySearchKata.IndexOf(arr, 0));
        Assert.Equal(-1, BinarySearchKata.IndexOf(arr, 4));
        Assert.Equal(-1, BinarySearchKata.IndexOf(arr, 100));
    }

    [Fact]
    public void Empty_array_returns_negative_one()
    {
        Assert.Equal(-1, BinarySearchKata.IndexOf(Array.Empty<int>(), 5));
    }

    [Fact]
    public void Lower_bound_returns_first_index_not_less_than_target()
    {
        int[] arr = { 1, 2, 2, 2, 3, 5 };
        Assert.Equal(1, BinarySearchKata.LowerBound(arr, 2));   // first 2
        Assert.Equal(4, BinarySearchKata.LowerBound(arr, 3));   // first 3
        Assert.Equal(5, BinarySearchKata.LowerBound(arr, 4));   // 4 missing → 5's index
        Assert.Equal(0, BinarySearchKata.LowerBound(arr, 0));   // before all
        Assert.Equal(6, BinarySearchKata.LowerBound(arr, 100)); // after all → length
    }

    [Fact]
    public void Upper_bound_returns_first_index_strictly_greater_than_target()
    {
        int[] arr = { 1, 2, 2, 2, 3, 5 };
        Assert.Equal(4, BinarySearchKata.UpperBound(arr, 2));   // past last 2
        Assert.Equal(5, BinarySearchKata.UpperBound(arr, 3));
        Assert.Equal(6, BinarySearchKata.UpperBound(arr, 5));
    }

    [Fact]
    public void Lower_minus_upper_gives_count_of_target()
    {
        int[] arr = { 1, 2, 2, 2, 3, 5 };
        Assert.Equal(3, BinarySearchKata.UpperBound(arr, 2) - BinarySearchKata.LowerBound(arr, 2));
        Assert.Equal(1, BinarySearchKata.UpperBound(arr, 3) - BinarySearchKata.LowerBound(arr, 3));
        Assert.Equal(0, BinarySearchKata.UpperBound(arr, 4) - BinarySearchKata.LowerBound(arr, 4));
    }
}
