using System.Collections.Concurrent;

namespace Solution;

public class UnsafeCounter
{
    private readonly Dictionary<string, int> _counts = new();

    // Race condition: read-modify-write is not atomic.
    public void Increment(string key)
    {
        if (_counts.TryGetValue(key, out var v))
            _counts[key] = v + 1;
        else
            _counts[key] = 1;
    }

    public int Get(string key) => _counts.GetValueOrDefault(key);
    public int DistinctKeys => _counts.Count;
}

public class LockedCounter
{
    private readonly Dictionary<string, int> _counts = new();
    private readonly Lock _gate = new();

    public void Increment(string key)
    {
        lock (_gate)
        {
            _counts[key] = _counts.GetValueOrDefault(key) + 1;
        }
    }

    public int Get(string key)
    {
        lock (_gate) { return _counts.GetValueOrDefault(key); }
    }

    public int DistinctKeys
    {
        get { lock (_gate) { return _counts.Count; } }
    }
}

public class ConcurrentCounter
{
    private readonly ConcurrentDictionary<string, int> _counts = new();

    // AddOrUpdate is atomic: the (key, oldValue → newValue) factory runs under a
    // per-bucket lock. No interleaving with other writers on the same bucket.
    public void Increment(string key) =>
        _counts.AddOrUpdate(key, addValueFactory: _ => 1, updateValueFactory: (_, v) => v + 1);

    public int Get(string key) => _counts.GetValueOrDefault(key);
    public int DistinctKeys => _counts.Count;
}
