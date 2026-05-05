using Solution;
using Xunit;

namespace Tests;

public class LowestCommonAncestorTests
{
    private static TreeNode N(int v, TreeNode? l = null, TreeNode? r = null) => new(v, l, r);

    private static TreeNode BuildBst() =>
        N(6,
            N(2, N(0), N(4, N(3), N(5))),
            N(8, N(7), N(9)));

    [Fact]
    public void Bst_lca_of_2_and_8_is_root_6()
    {
        var root = BuildBst();
        Assert.Equal(6, LowestCommonAncestor.InBst(root, 2, 8)!.Value);
    }

    [Fact]
    public void Bst_lca_of_3_and_5_is_4()
    {
        var root = BuildBst();
        Assert.Equal(4, LowestCommonAncestor.InBst(root, 3, 5)!.Value);
    }

    [Fact]
    public void Bst_lca_when_one_is_ancestor_of_the_other()
    {
        var root = BuildBst();
        // 2's subtree contains 4 → LCA(2,4) = 2.
        Assert.Equal(2, LowestCommonAncestor.InBst(root, 2, 4)!.Value);
    }

    [Fact]
    public void Bst_lca_arguments_can_be_swapped()
    {
        var root = BuildBst();
        Assert.Equal(LowestCommonAncestor.InBst(root, 0, 5)!.Value,
                     LowestCommonAncestor.InBst(root, 5, 0)!.Value);
    }

    [Fact]
    public void Bst_returns_null_when_either_value_is_missing()
    {
        var root = BuildBst();
        Assert.Null(LowestCommonAncestor.InBst(root, 100, 200));
    }

    [Fact]
    public void Binary_tree_lca_works_when_BST_property_does_not_hold()
    {
        // Not a BST — values are arbitrary.
        var p = N(7);
        var q = N(4);
        var root = N(3,
            N(5, N(6), N(2, p, N(0))),
            N(1, N(0), N(8, q, N(0))));

        var lca = LowestCommonAncestor.InBinaryTree(root, p, q);
        Assert.NotNull(lca);
        Assert.Equal(3, lca!.Value);
    }

    [Fact]
    public void Binary_tree_lca_when_one_is_descendant_of_other()
    {
        var deep = N(9);
        var p = N(5, N(6), N(2, N(7), deep));
        var root = N(3, p, N(1));
        var lca = LowestCommonAncestor.InBinaryTree(root, p, deep);
        Assert.Equal(p, lca);
    }

    [Fact]
    public void Empty_tree_returns_null()
    {
        Assert.Null(LowestCommonAncestor.InBst(null, 1, 2));
    }
}
