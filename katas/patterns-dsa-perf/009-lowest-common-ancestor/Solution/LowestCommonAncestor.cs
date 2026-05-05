namespace Solution;

public sealed class TreeNode
{
    public int Value;
    public TreeNode? Left;
    public TreeNode? Right;
    public TreeNode(int v, TreeNode? l = null, TreeNode? r = null) { Value = v; Left = l; Right = r; }
}

public static class LowestCommonAncestor
{
    // BST version — exploits ordering. O(h) time, O(1) space iterative.
    public static TreeNode? InBst(TreeNode? root, int p, int q)
    {
        var (lo, hi) = p < q ? (p, q) : (q, p);
        var current = root;
        while (current is not null)
        {
            if (current.Value > hi) current = current.Left;
            else if (current.Value < lo) current = current.Right;
            else return current;     // lo ≤ current.Value ≤ hi → split point
        }
        return null;
    }

    // General binary tree — works without BST property. O(n) time, O(h) stack.
    public static TreeNode? InBinaryTree(TreeNode? root, TreeNode p, TreeNode q)
    {
        if (root is null || root == p || root == q) return root;
        var left = InBinaryTree(root.Left, p, q);
        var right = InBinaryTree(root.Right, p, q);
        if (left is not null && right is not null) return root;
        return left ?? right;
    }
}
