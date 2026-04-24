using System.Runtime.CompilerServices;

namespace Solution;

public static class HotLogger
{
    public static string FormatBroken(int userId, int statusCode, object payload, DateTime at) =>
        "user=" + userId + " status=" + statusCode + " payload=" + payload + " at=" + at.ToString("O");

    public static string FormatFast(int userId, int statusCode, ReadOnlySpan<char> payload, DateTime at)
    {
        Span<char> buf = stackalloc char[128];
        var h = new DefaultInterpolatedStringHandler(0, 4, null, buf);
        h.AppendLiteral("user=");
        h.AppendFormatted(userId);
        h.AppendLiteral(" status=");
        h.AppendFormatted(statusCode);
        h.AppendLiteral(" payload=");
        h.AppendFormatted(payload);
        h.AppendLiteral(" at=");
        h.AppendFormatted(at, "O");
        return h.ToStringAndClear();
    }
}
