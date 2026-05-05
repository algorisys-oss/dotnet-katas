using Solution;
using Xunit;

namespace Tests;

public class SymmetricTreeTests
{
    private static TreeNode N(int v, TreeNode? l = null, TreeNode? r = null) => new(v, l, r);

    [Fact]
    public void Empty_tree_is_symmetric()
    {
        Assert.True(SymmetricTree.IsSymmetric(null));
        Assert.True(SymmetricTree.IsSymmetricIterative(null));
    }

    [Fact]
    public void Single_node_is_symmetric()
    {
        var t = N(1);
        Assert.True(SymmetricTree.IsSymmetric(t));
        Assert.True(SymmetricTree.IsSymmetricIterative(t));
    }

    [Fact]
    public void Mirrored_tree_is_symmetric()
    {
        //       1
        //      / \
        //     2   2
        //    / \ / \
        //   3  4 4  3
        var t = N(1,
            N(2, N(3), N(4)),
            N(2, N(4), N(3)));
        Assert.True(SymmetricTree.IsSymmetric(t));
        Assert.True(SymmetricTree.IsSymmetricIterative(t));
    }

    [Fact]
    public void Same_values_wrong_position_is_NOT_symmetric()
    {
        //       1
        //      / \
        //     2   2
        //      \   \
        //       3   3       ← both rights present; not mirrored
        var t = N(1,
            N(2, null, N(3)),
            N(2, null, N(3)));
        Assert.False(SymmetricTree.IsSymmetric(t));
        Assert.False(SymmetricTree.IsSymmetricIterative(t));
    }

    [Fact]
    public void Different_values_at_mirrored_position_is_NOT_symmetric()
    {
        var t = N(1,
            N(2, N(3), N(4)),
            N(2, N(4), N(5)));
        Assert.False(SymmetricTree.IsSymmetric(t));
    }

    [Fact]
    public void One_subtree_missing_is_NOT_symmetric()
    {
        var t = N(1, N(2), null);
        Assert.False(SymmetricTree.IsSymmetric(t));
    }

    [Fact]
    public void Recursive_and_iterative_agree_on_random_inputs()
    {
        var rng = new Random(99);
        for (int trial = 0; trial < 30; trial++)
        {
            var t = BuildRandom(rng, depth: rng.Next(0, 5));
            Assert.Equal(SymmetricTree.IsSymmetric(t), SymmetricTree.IsSymmetricIterative(t));
        }
    }

    private static TreeNode? BuildRandom(Random rng, int depth)
    {
        if (depth <= 0) return null;
        return N(rng.Next(0, 5),
            rng.NextDouble() < 0.7 ? BuildRandom(rng, depth - 1) : null,
            rng.NextDouble() < 0.7 ? BuildRandom(rng, depth - 1) : null);
    }
}
