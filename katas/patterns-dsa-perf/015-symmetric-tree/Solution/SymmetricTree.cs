namespace Solution;

public sealed class TreeNode
{
    public int Value;
    public TreeNode? Left;
    public TreeNode? Right;
    public TreeNode(int v, TreeNode? l = null, TreeNode? r = null) { Value = v; Left = l; Right = r; }
}

public static class SymmetricTree
{
    public static bool IsSymmetric(TreeNode? root) =>
        root is null || Mirror(root.Left, root.Right);

    private static bool Mirror(TreeNode? a, TreeNode? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        if (a.Value != b.Value) return false;
        return Mirror(a.Left, b.Right) && Mirror(a.Right, b.Left);
    }

    public static bool IsSymmetricIterative(TreeNode? root)
    {
        if (root is null) return true;
        var queue = new Queue<(TreeNode?, TreeNode?)>();
        queue.Enqueue((root.Left, root.Right));
        while (queue.Count > 0)
        {
            var (a, b) = queue.Dequeue();
            if (a is null && b is null) continue;
            if (a is null || b is null) return false;
            if (a.Value != b.Value) return false;
            queue.Enqueue((a.Left, b.Right));
            queue.Enqueue((a.Right, b.Left));
        }
        return true;
    }
}
