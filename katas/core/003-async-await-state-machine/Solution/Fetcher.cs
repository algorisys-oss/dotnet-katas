namespace Solution;

public interface IStringFetcher
{
    Task<string> GetAsync(string url);
}

public sealed class Fetcher
{
    private readonly IStringFetcher _source;
    public Fetcher(IStringFetcher source) => _source = source;

    public async Task<int> FetchAndParseAsync(string url)
    {
        var body = await _source.GetAsync(url);
        return int.Parse(body);
    }

    // ValueTask variant: sync-completes when the source already has a cached string.
    public async ValueTask<int> FetchAndParseValueAsync(string url)
    {
        var body = await _source.GetAsync(url);
        return int.Parse(body);
    }
}

public sealed class CannedFetcher : IStringFetcher
{
    private readonly string _body;
    private readonly bool _syncComplete;
    public CannedFetcher(string body, bool syncComplete = true)
    {
        _body = body;
        _syncComplete = syncComplete;
    }

    public Task<string> GetAsync(string url) =>
        _syncComplete
            ? Task.FromResult(_body)
            : Task.Run(async () => { await Task.Delay(1); return _body; });
}

public sealed class ThrowingFetcher : IStringFetcher
{
    public Task<string> GetAsync(string url) => throw new InvalidOperationException("boom");
}
