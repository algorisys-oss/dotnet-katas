namespace Solution;

public class CachedFetcher
{
    private int? _cached;
    public int RemoteCalls { get; private set; }

    // Task<int> — always allocates a Task object, even when the result is
    // immediately available from the cache.
    public async Task<int> GetWithTaskAsync()
    {
        if (_cached is { } v) return v;
        await Task.Delay(1);
        RemoteCalls++;
        _cached = 42;
        return _cached.Value;
    }

    // ValueTask<int> — synchronous-completion fast path doesn't allocate.
    // Allocates only when the awaited operation actually yields control.
    public ValueTask<int> GetWithValueTaskAsync()
    {
        if (_cached is { } v) return new ValueTask<int>(v);   // sync, zero alloc
        return SlowPathAsync();
    }

    private async ValueTask<int> SlowPathAsync()
    {
        await Task.Delay(1);
        RemoteCalls++;
        _cached = 42;
        return _cached.Value;
    }

    public void Reset()
    {
        _cached = null;
        RemoteCalls = 0;
    }
}
