using Solution;
using Xunit;

namespace Tests;

public class TreeSerializerTests
{
    private static TreeNode N(int v, TreeNode? l = null, TreeNode? r = null) => new(v, l, r);

    private static bool Equal(TreeNode? a, TreeNode? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return a.Value == b.Value && Equal(a.Left, b.Left) && Equal(a.Right, b.Right);
    }

    [Fact]
    public void Empty_tree_round_trips()
    {
        var s = TreeSerializer.Serialize(null);
        var t = TreeSerializer.Deserialize(s);
        Assert.Null(t);
    }

    [Fact]
    public void Single_node_round_trips()
    {
        var t1 = N(42);
        var s = TreeSerializer.Serialize(t1);
        var t2 = TreeSerializer.Deserialize(s);
        Assert.True(Equal(t1, t2));
    }

    [Fact]
    public void Skewed_left_round_trips()
    {
        var t1 = N(1, N(2, N(3, N(4))));
        var s = TreeSerializer.Serialize(t1);
        var t2 = TreeSerializer.Deserialize(s);
        Assert.True(Equal(t1, t2));
    }

    [Fact]
    public void Skewed_right_round_trips()
    {
        var t1 = N(1, null, N(2, null, N(3, null, N(4))));
        var s = TreeSerializer.Serialize(t1);
        var t2 = TreeSerializer.Deserialize(s);
        Assert.True(Equal(t1, t2));
    }

    [Fact]
    public void Balanced_tree_round_trips()
    {
        var t1 = N(1, N(2, N(4), N(5)), N(3, N(6), N(7)));
        var s = TreeSerializer.Serialize(t1);
        var t2 = TreeSerializer.Deserialize(s);
        Assert.True(Equal(t1, t2));
    }

    [Fact]
    public void Negative_values_round_trip()
    {
        var t1 = N(-5, N(-10), N(int.MinValue, null, N(int.MaxValue)));
        var s = TreeSerializer.Serialize(t1);
        var t2 = TreeSerializer.Deserialize(s);
        Assert.True(Equal(t1, t2));
    }

    [Fact]
    public void Format_uses_null_sentinel()
    {
        var t = N(1, N(2), null);
        var s = TreeSerializer.Serialize(t);
        Assert.Contains("#", s);
        Assert.StartsWith("1,", s);
    }
}
