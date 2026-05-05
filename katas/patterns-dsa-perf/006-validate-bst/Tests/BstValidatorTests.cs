using Solution;
using Xunit;

namespace Tests;

public class BstValidatorTests
{
    private static TreeNode N(int v, TreeNode? l = null, TreeNode? r = null) => new(v, l, r);

    [Fact]
    public void Empty_tree_is_valid()
    {
        Assert.True(BstValidator.IsValid(null));
        Assert.True(BstValidator.IsValidInorder(null));
        Assert.True(BstValidator.IsValidLocalOnly(null));
    }

    [Fact]
    public void Single_node_is_valid()
    {
        var t = N(42);
        Assert.True(BstValidator.IsValid(t));
        Assert.True(BstValidator.IsValidInorder(t));
    }

    [Fact]
    public void Balanced_valid_bst()
    {
        var t = N(5, N(3, N(1), N(4)), N(8, N(7), N(9)));
        Assert.True(BstValidator.IsValid(t));
        Assert.True(BstValidator.IsValidInorder(t));
        Assert.True(BstValidator.IsValidLocalOnly(t));
    }

    [Fact]
    public void Local_check_misses_grandchild_violation()
    {
        // Right grandchild of root (1) is < root (5) — violates BST.
        var t = N(5, N(3), N(8, N(1), N(9)));

        Assert.False(BstValidator.IsValid(t));
        Assert.False(BstValidator.IsValidInorder(t));
        Assert.True(BstValidator.IsValidLocalOnly(t));   // the bug
    }

    [Fact]
    public void Equal_values_are_not_valid_in_strict_BST()
    {
        var t = N(5, N(5), null);
        Assert.False(BstValidator.IsValid(t));
        Assert.False(BstValidator.IsValidInorder(t));
    }

    [Fact]
    public void Boundary_values_int_min_and_max_are_valid()
    {
        var t = N(0, N(int.MinValue), N(int.MaxValue));
        Assert.True(BstValidator.IsValid(t));
        Assert.True(BstValidator.IsValidInorder(t));
    }

    [Fact]
    public void Right_subtree_violation_detected()
    {
        var t = N(5, N(3), N(8, N(7), N(4)));   // 4 < 5
        Assert.False(BstValidator.IsValid(t));
        Assert.False(BstValidator.IsValidInorder(t));
    }

    [Fact]
    public void Left_subtree_violation_detected()
    {
        var t = N(5, N(3, null, N(7)), N(8));   // 7 > 5
        Assert.False(BstValidator.IsValid(t));
        Assert.False(BstValidator.IsValidInorder(t));
    }
}
