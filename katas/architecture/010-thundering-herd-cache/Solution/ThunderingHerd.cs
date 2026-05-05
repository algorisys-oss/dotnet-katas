namespace Solution;

public sealed record CacheEntry<T>(T Value, DateTimeOffset ExpiresAt, TimeSpan Ttl)
{
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    // For probabilistic early expiration (XFetch).
    // Returns true if we should refresh proactively, even though the entry is still valid.
    public bool ShouldEarlyRefresh(DateTimeOffset now, double beta, double computeCost, Random rng)
    {
        if (now >= ExpiresAt) return true;
        var lifetime = Ttl.TotalSeconds;
        var remaining = (ExpiresAt - now).TotalSeconds;
        // XFetch formula: refresh probability rises as we approach expiry.
        // computeCost is the time the recompute takes (in seconds); higher cost → refresh earlier.
        var probability = computeCost * beta * Math.Log(rng.NextDouble());
        return -probability >= remaining;
    }
}

// Naive cache: every expired key gets re-fetched by ALL concurrent callers.
public class NaiveCache<T> where T : class
{
    private readonly Dictionary<string, CacheEntry<T>> _store = new();
    private readonly Lock _gate = new();
    private long _fetches;
    public long FetchCount => Interlocked.Read(ref _fetches);

    public async Task<T> GetOrFetchAsync(string key, TimeSpan ttl, Func<Task<T>> fetch, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_store.TryGetValue(key, out var existing) && !existing.IsExpired(now))
                return existing.Value;
        }

        // Cache miss or expired — every caller here triggers a fetch.
        Interlocked.Increment(ref _fetches);
        var value = await fetch();

        lock (_gate)
        {
            _store[key] = new CacheEntry<T>(value, now + ttl, ttl);
        }
        return value;
    }
}

// Coalesced cache: simultaneous fetches for the same key all wait for ONE fetch.
public class CoalescedCache<T> where T : class
{
    private readonly Dictionary<string, CacheEntry<T>> _store = new();
    private readonly Dictionary<string, Task<T>> _inFlight = new();
    private readonly Lock _gate = new();
    private long _fetches;
    public long FetchCount => Interlocked.Read(ref _fetches);

    public Task<T> GetOrFetchAsync(string key, TimeSpan ttl, Func<Task<T>> fetch, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_store.TryGetValue(key, out var existing) && !existing.IsExpired(now))
                return Task.FromResult(existing.Value);

            // Already a fetch in flight for this key? Wait for it.
            if (_inFlight.TryGetValue(key, out var pending))
                return pending;

            // Register BEFORE running the fetch so a synchronous fetch can't
            // race with the inFlight cleanup.
            var tcs = new TaskCompletionSource<T>();
            _inFlight[key] = tcs.Task;
            _ = RunAndSettleAsync(key, ttl, fetch, now, tcs);
            return tcs.Task;
        }
    }

    private async Task RunAndSettleAsync(string key, TimeSpan ttl, Func<Task<T>> fetch, DateTimeOffset now, TaskCompletionSource<T> tcs)
    {
        try
        {
            Interlocked.Increment(ref _fetches);
            var value = await fetch();
            lock (_gate)
            {
                _store[key] = new CacheEntry<T>(value, now + ttl, ttl);
                _inFlight.Remove(key);
            }
            tcs.SetResult(value);
        }
        catch (Exception ex)
        {
            lock (_gate) _inFlight.Remove(key);
            tcs.SetException(ex);
        }
    }
}

// Probabilistic early refresh (XFetch): even before TTL, occasionally trigger
// background refresh so the cache rarely sees the actual expiry.
public class XFetchCache<T> where T : class
{
    private readonly Dictionary<string, CacheEntry<T>> _store = new();
    private readonly Lock _gate = new();
    private readonly Random _rng = new();
    public double Beta { get; init; } = 1.0;
    public TimeSpan AssumedComputeCost { get; init; } = TimeSpan.FromMilliseconds(100);

    private long _fetches;
    public long FetchCount => Interlocked.Read(ref _fetches);

    public async Task<T> GetOrFetchAsync(string key, TimeSpan ttl, Func<Task<T>> fetch, DateTimeOffset now)
    {
        bool shouldRefresh;
        T? cached;
        lock (_gate)
        {
            if (!_store.TryGetValue(key, out var existing))
            {
                shouldRefresh = true;
                cached = null;
            }
            else
            {
                shouldRefresh = existing.ShouldEarlyRefresh(now, Beta, AssumedComputeCost.TotalSeconds, _rng);
                cached = existing.Value;
            }
        }

        if (!shouldRefresh) return cached!;

        Interlocked.Increment(ref _fetches);
        var value = await fetch();
        lock (_gate) _store[key] = new CacheEntry<T>(value, now + ttl, ttl);
        return value;
    }
}
