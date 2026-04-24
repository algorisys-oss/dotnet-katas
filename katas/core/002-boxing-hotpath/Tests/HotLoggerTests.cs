using Solution;
using Xunit;

namespace Tests;

public class HotLoggerTests
{
    private static readonly DateTime SampleAt = new DateTime(2024, 4, 24, 10, 15, 30, DateTimeKind.Utc);
    private static readonly string ExpectedAt = SampleAt.ToString("O");

    [Fact]
    public void FormatFast_matches_broken_output_shape()
    {
        var broken = HotLogger.FormatBroken(7, 200, "ok", SampleAt);
        var fast = HotLogger.FormatFast(7, 200, "ok", SampleAt);
        Assert.Equal(broken, fast);
    }

    [Fact]
    public void FormatFast_contains_all_fields()
    {
        var s = HotLogger.FormatFast(42, 500, "nope", SampleAt);
        Assert.Contains("user=42", s);
        Assert.Contains("status=500", s);
        Assert.Contains("payload=nope", s);
        Assert.Contains($"at={ExpectedAt}", s);
    }

    [Fact]
    public void FormatFast_handles_empty_payload()
    {
        var s = HotLogger.FormatFast(1, 204, ReadOnlySpan<char>.Empty, SampleAt);
        Assert.Contains("payload= ", s);
    }

    [Fact]
    public void FormatFast_handles_large_payload_under_buffer_limit()
    {
        var payload = new string('x', 60);
        var s = HotLogger.FormatFast(1, 200, payload, SampleAt);
        Assert.Contains("payload=" + payload, s);
    }
}
