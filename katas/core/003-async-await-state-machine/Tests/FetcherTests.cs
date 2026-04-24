using Solution;
using Xunit;

namespace Tests;

public class FetcherTests
{
    [Fact]
    public async Task Parses_sync_completed_result()
    {
        var f = new Fetcher(new CannedFetcher("42"));
        Assert.Equal(42, await f.FetchAndParseAsync("https://x"));
    }

    [Fact]
    public async Task Parses_async_completed_result()
    {
        var f = new Fetcher(new CannedFetcher("99", syncComplete: false));
        Assert.Equal(99, await f.FetchAndParseAsync("https://x"));
    }

    [Fact]
    public async Task Surface_exception_from_source()
    {
        var f = new Fetcher(new ThrowingFetcher());
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.FetchAndParseAsync("https://x"));
    }

    [Fact]
    public async Task Surface_parse_error_from_body()
    {
        var f = new Fetcher(new CannedFetcher("not-a-number"));
        await Assert.ThrowsAsync<FormatException>(() => f.FetchAndParseAsync("https://x"));
    }

    [Fact]
    public async Task ValueTask_variant_works_on_sync_path()
    {
        var f = new Fetcher(new CannedFetcher("7"));
        Assert.Equal(7, await f.FetchAndParseValueAsync("https://x"));
    }
}
