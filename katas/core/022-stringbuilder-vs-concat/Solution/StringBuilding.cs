using System.Text;

namespace Solution;

public static class StringBuilding
{
    // BAD — repeated concatenation in a loop. Allocates a new string each iteration.
    // For N rows, this is O(N²) work and N intermediate strings on the heap.
    public static string ConcatLoop(IEnumerable<string[]> rows)
    {
        string result = "";
        foreach (var row in rows)
        {
            result += string.Join(",", row);
            result += "\n";
        }
        return result;
    }

    // GOOD — StringBuilder grows its internal char buffer; one final ToString allocation.
    public static string StringBuilderLoop(IEnumerable<string[]> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            sb.AppendJoin(',', row);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    // ALSO FINE — for a known-small, fixed number of pieces, plain concatenation is
    // optimised by the compiler into a single string.Concat call. No StringBuilder needed.
    public static string ThreeStringsConcat(string a, string b, string c) =>
        a + " " + b + " " + c;

    // Interpolation behaves the same as concat for small fixed counts (.NET 6+ uses
    // DefaultInterpolatedStringHandler under the hood).
    public static string InterpolatedSmall(string user, int orderId) =>
        $"User {user} placed order {orderId}";

    // Sized hint — pre-allocate a StringBuilder when you know the rough size.
    // Avoids reallocations during AppendXxx.
    public static string StringBuilderWithCapacity(IEnumerable<string[]> rows, int approxBytes)
    {
        var sb = new StringBuilder(capacity: approxBytes);
        foreach (var row in rows)
        {
            sb.AppendJoin(',', row);
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
