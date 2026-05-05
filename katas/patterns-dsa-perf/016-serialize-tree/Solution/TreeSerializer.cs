using System.Text;

namespace Solution;

public sealed class TreeNode
{
    public int Value;
    public TreeNode? Left;
    public TreeNode? Right;
    public TreeNode(int v, TreeNode? l = null, TreeNode? r = null) { Value = v; Left = l; Right = r; }
}

public static class TreeSerializer
{
    private const string NullToken = "#";

    public static string Serialize(TreeNode? root)
    {
        var sb = new StringBuilder();
        SerializeRec(root, sb);
        return sb.ToString();
    }

    private static void SerializeRec(TreeNode? node, StringBuilder sb)
    {
        if (node is null) { sb.Append(NullToken).Append(','); return; }
        sb.Append(node.Value).Append(',');
        SerializeRec(node.Left, sb);
        SerializeRec(node.Right, sb);
    }

    public static TreeNode? Deserialize(string data)
    {
        if (string.IsNullOrEmpty(data)) return null;
        int idx = 0;
        return DeserializeRec(data, ref idx);
    }

    private static TreeNode? DeserializeRec(string data, ref int idx)
    {
        int comma = data.IndexOf(',', idx);
        if (comma < 0) return null;
        var token = data.AsSpan(idx, comma - idx);
        idx = comma + 1;

        if (token.SequenceEqual(NullToken)) return null;

        int value = int.Parse(token);
        var node = new TreeNode(value);
        node.Left = DeserializeRec(data, ref idx);
        node.Right = DeserializeRec(data, ref idx);
        return node;
    }
}
