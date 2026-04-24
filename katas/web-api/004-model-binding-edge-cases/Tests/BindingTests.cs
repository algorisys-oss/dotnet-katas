using Solution;
using Xunit;

namespace Tests;

public class BindingTests
{
    [Fact]
    public void Repeated_keys_bind_to_array()
    {
        var ids = QueryBinding.BindRepeatedIds(new[] { "1", "2", "3" });
        Assert.Equal(new[] { 1, 2, 3 }, ids);
    }

    [Fact]
    public void Comma_separated_single_key_does_not_bind_with_default_path()
    {
        // Mimics the default int[] binder receiving a single "1,2,3" value.
        var ids = QueryBinding.BindRepeatedIds(new[] { "1,2,3" });
        Assert.Empty(ids);
    }

    [Fact]
    public void IntList_TryParse_handles_csv()
    {
        Assert.True(IntList.TryParse("1, 2 ,3", null, out var v));
        Assert.Equal(new[] { 1, 2, 3 }, v.Values);
    }

    [Fact]
    public void IntList_TryParse_fails_on_bad_item()
    {
        Assert.False(IntList.TryParse("1,x,3", null, out _));
    }

    [Fact]
    public void IntList_TryParse_empty_is_empty_success()
    {
        Assert.True(IntList.TryParse("", null, out var v));
        Assert.Empty(v.Values);
    }

    [Fact]
    public void BindEither_accepts_both_shapes()
    {
        Assert.Equal(new[] { 1, 2, 3 }, QueryBinding.BindEither(new[] { "1,2,3" }));
        Assert.Equal(new[] { 1, 2, 3 }, QueryBinding.BindEither(new[] { "1", "2", "3" }));
        Assert.Equal(new[] { 1, 2, 3 }, QueryBinding.BindEither(new[] { "1", "2,3" }));
    }
}
