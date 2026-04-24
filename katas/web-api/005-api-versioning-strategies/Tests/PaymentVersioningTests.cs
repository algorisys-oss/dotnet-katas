using Solution;
using Xunit;

namespace Tests;

public class PaymentVersioningTests
{
    private static readonly PaymentRecord Sample = new(1, 100.50m, "INR");

    [Fact]
    public void V1_keeps_decimal_amount()
    {
        var v1 = PaymentMapper.ToV1(Sample);
        Assert.Equal(100.50m, v1.Amount);
        Assert.Equal("INR", v1.Currency);
    }

    [Fact]
    public void V2_converts_to_minor_units_for_two_decimal_currency()
    {
        var v2 = PaymentMapper.ToV2(Sample);
        Assert.Equal(10050, v2.Amount.Minor);
        Assert.Equal("INR", v2.Amount.Currency);
    }

    [Fact]
    public void V2_zero_decimals_for_JPY()
    {
        var v2 = PaymentMapper.ToV2(new PaymentRecord(1, 1000m, "JPY"));
        Assert.Equal(1000, v2.Amount.Minor);
    }

    [Fact]
    public void V2_three_decimals_for_BHD()
    {
        var v2 = PaymentMapper.ToV2(new PaymentRecord(1, 1.234m, "BHD"));
        Assert.Equal(1234, v2.Amount.Minor);
    }

    [Theory]
    [InlineData("/v1/payments/7", 1, ApiSource.UrlSegment)]
    [InlineData("/v2/payments/7", 2, ApiSource.UrlSegment)]
    [InlineData("/payments/7", 1, ApiSource.UrlSegment)] // default
    public void Url_segment_wins(string path, int expected, ApiSource expectedSource)
    {
        var v = ApiVersionResolver.Resolve(
            path,
            new Dictionary<string, string>(),
            new Dictionary<string, string>(),
            out var src);
        Assert.Equal(expected, v);
        Assert.Equal(expectedSource, src);
    }

    [Fact]
    public void Query_version_resolves_when_no_url_segment()
    {
        var v = ApiVersionResolver.Resolve(
            "/payments/7",
            new Dictionary<string, string> { ["api-version"] = "2.0" },
            new Dictionary<string, string>(),
            out var src);
        Assert.Equal(2, v);
        Assert.Equal(ApiSource.Query, src);
    }

    [Fact]
    public void Header_version_resolves_when_no_url_or_query()
    {
        var v = ApiVersionResolver.Resolve(
            "/payments/7",
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["Api-Version"] = "2.0" },
            out var src);
        Assert.Equal(2, v);
        Assert.Equal(ApiSource.Header, src);
    }

    [Fact]
    public void Media_type_version_resolves_last()
    {
        var v = ApiVersionResolver.Resolve(
            "/payments/7",
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["Accept"] = "application/vnd.acme.v3+json" },
            out var src);
        Assert.Equal(3, v);
        Assert.Equal(ApiSource.MediaType, src);
    }
}
