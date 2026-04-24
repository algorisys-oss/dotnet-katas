using Solution;
using Xunit;

namespace Tests;

public class LruCacheTests
{
    [Fact]
    public void Put_and_TryGet_basic()
    {
        var cache = new LruCache<string, int>(capacity: 2);
        cache.Put("a", 1);
        cache.Put("b", 2);

        Assert.True(cache.TryGet("a", out var av));
        Assert.Equal(1, av);
        Assert.True(cache.TryGet("b", out var bv));
        Assert.Equal(2, bv);
    }

    [Fact]
    public void TryGet_returns_false_for_missing_key()
    {
        var cache = new LruCache<string, int>(capacity: 2);
        Assert.False(cache.TryGet("missing", out var v));
        Assert.Equal(0, v);
    }

    [Fact]
    public void Evicts_least_recently_used_on_put()
    {
        var cache = new LruCache<string, int>(capacity: 2);
        cache.Put("a", 1);
        cache.Put("b", 2);
        cache.Put("c", 3); // evicts "a"

        Assert.False(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Fact]
    public void TryGet_promotes_key_to_most_recent()
    {
        var cache = new LruCache<string, int>(capacity: 2);
        cache.Put("a", 1);
        cache.Put("b", 2);
        cache.TryGet("a", out _);    // now order is a (MRU), b (LRU)
        cache.Put("c", 3);           // evicts "b"

        Assert.True(cache.TryGet("a", out _));
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Fact]
    public void Update_existing_key_does_not_evict()
    {
        var cache = new LruCache<string, int>(capacity: 2);
        cache.Put("a", 1);
        cache.Put("b", 2);
        cache.Put("a", 99);          // update, not insert — no eviction

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("a", out var av));
        Assert.Equal(99, av);
        Assert.True(cache.TryGet("b", out _));
    }

    [Fact]
    public void Eviction_callback_fires_with_evicted_entry()
    {
        var cache = new LruCache<string, int>(capacity: 2);
        string? evictedKey = null;
        int evictedVal = -1;
        cache.OnEvicted = (k, v) => { evictedKey = k; evictedVal = v; };

        cache.Put("a", 1);
        cache.Put("b", 2);
        cache.Put("c", 3);

        Assert.Equal("a", evictedKey);
        Assert.Equal(1, evictedVal);
    }

    [Fact]
    public void Keys_enumerated_most_recent_first()
    {
        var cache = new LruCache<string, int>(capacity: 3);
        cache.Put("a", 1);
        cache.Put("b", 2);
        cache.Put("c", 3);
        cache.TryGet("a", out _);  // a becomes MRU

        Assert.Equal(new[] { "a", "c", "b" }, cache.KeysMostRecentFirst());
    }

    [Fact]
    public void Capacity_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<int, int>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<int, int>(-1));
    }

    [Fact]
    public void Respects_custom_comparer()
    {
        var cache = new LruCache<string, int>(capacity: 2, StringComparer.OrdinalIgnoreCase);
        cache.Put("Key", 1);
        Assert.True(cache.TryGet("KEY", out var v));
        Assert.Equal(1, v);
    }
}
