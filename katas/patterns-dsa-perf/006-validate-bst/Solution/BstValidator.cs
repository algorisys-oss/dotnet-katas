namespace Solution;

public sealed class TreeNode
{
    public int Value;
    public TreeNode? Left;
    public TreeNode? Right;

    public TreeNode(int value, TreeNode? left = null, TreeNode? right = null)
    {
        Value = value;
        Left = left;
        Right = right;
    }
}

public static class BstValidator
{
    // Naive trap: only checks immediate children. Wrong on
    //    5
    //   / \
    //  3   8
    //     / \
    //    1   9   ← 1 < 5 violates BST but parent's local check passes.
    public static bool IsValidLocalOnly(TreeNode? node)
    {
        if (node is null) return true;
        if (node.Left is not null && node.Left.Value >= node.Value) return false;
        if (node.Right is not null && node.Right.Value <= node.Value) return false;
        return IsValidLocalOnly(node.Left) && IsValidLocalOnly(node.Right);
    }

    public static bool IsValid(TreeNode? root) => Bounded(root, long.MinValue, long.MaxValue);

    private static bool Bounded(TreeNode? node, long lo, long hi)
    {
        if (node is null) return true;
        if (node.Value <= lo || node.Value >= hi) return false;
        return Bounded(node.Left, lo, node.Value)
            && Bounded(node.Right, node.Value, hi);
    }

    public static bool IsValidInorder(TreeNode? root)
    {
        var stack = new Stack<TreeNode>();
        var current = root;
        long previous = long.MinValue;

        while (current is not null || stack.Count > 0)
        {
            while (current is not null)
            {
                stack.Push(current);
                current = current.Left;
            }

            current = stack.Pop();

            if (current.Value <= previous) return false;
            previous = current.Value;

            current = current.Right;
        }

        return true;
    }
}
