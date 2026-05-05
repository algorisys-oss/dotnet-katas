using Solution;
using Xunit;

namespace Tests;

public class ThunderingHerdTests
{
    [Fact]
    public async Task Naive_cache_lets_every_concurrent_miss_fetch_independently()
    {
        var cache = new NaiveCache<string>();
        var now = DateTimeOffset.UtcNow;

        async Task<string> SlowFetch()
        {
            await Task.Delay(50);     // simulate slow downstream
            return "value";
        }

        // 50 concurrent callers for the same uncached key.
        var tasks = Enumerable.Range(0, 50)
            .Select(_ => cache.GetOrFetchAsync("k", TimeSpan.FromSeconds(60), SlowFetch, now))
            .ToArray();

        await Task.WhenAll(tasks);

        // Each one tried to fetch — naive doesn't coalesce.
        Assert.True(cache.FetchCount > 1, $"Expected >1 fetches; got {cache.FetchCount}");
    }

    [Fact]
    public async Task Coalesced_cache_collapses_concurrent_misses_to_one_fetch()
    {
        var cache = new CoalescedCache<string>();
        var now = DateTimeOffset.UtcNow;

        async Task<string> SlowFetch()
        {
            await Task.Delay(50);
            return "value";
        }

        var tasks = Enumerable.Range(0, 50)
            .Select(_ => cache.GetOrFetchAsync("k", TimeSpan.FromSeconds(60), SlowFetch, now))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.Equal("value", r));
        Assert.Equal(1, cache.FetchCount);
    }

    [Fact]
    public async Task Coalesced_cache_after_ttl_expires_fetches_once_more()
    {
        var cache = new CoalescedCache<string>();
        var t0 = DateTimeOffset.UtcNow;

        await cache.GetOrFetchAsync("k", TimeSpan.FromSeconds(1), () => Task.FromResult("v1"), t0);
        Assert.Equal(1, cache.FetchCount);

        // Time-shifted lookup past TTL — refetch.
        var t1 = t0.AddSeconds(2);
        await cache.GetOrFetchAsync("k", TimeSpan.FromSeconds(1), () => Task.FromResult("v2"), t1);
        Assert.Equal(2, cache.FetchCount);
    }

    [Fact]
    public async Task XFetch_refreshes_pre_emptively_smoothing_load()
    {
        var cache = new XFetchCache<string>
        {
            Beta = 5.0,    // aggressive — refresh sooner
            AssumedComputeCost = TimeSpan.FromMilliseconds(50)
        };
        var t0 = DateTimeOffset.UtcNow;

        // Initial population.
        await cache.GetOrFetchAsync("k", TimeSpan.FromSeconds(1), () => Task.FromResult("v"), t0);

        // Many polls during the cache lifetime; some may probabilistically trigger early refresh.
        var fetchesBefore = cache.FetchCount;
        for (int i = 0; i < 200; i++)
        {
            // Poll near end of TTL where probability rises sharply.
            var t = t0.AddMilliseconds(900 + i * 0.5);
            await cache.GetOrFetchAsync("k", TimeSpan.FromSeconds(1), () => Task.FromResult("v"), t);
        }

        // Should have triggered at least one early refresh before strict expiry.
        Assert.True(cache.FetchCount > fetchesBefore,
            $"Expected at least one early refresh; got {cache.FetchCount - fetchesBefore}");
    }

    [Fact]
    public async Task Different_keys_dont_block_each_other()
    {
        var cache = new CoalescedCache<string>();
        var now = DateTimeOffset.UtcNow;

        var tasks = Enumerable.Range(0, 10)
            .Select(i => cache.GetOrFetchAsync($"k{i}", TimeSpan.FromSeconds(60),
                async () => { await Task.Delay(10); return $"v{i}"; }, now))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(10, cache.FetchCount);   // 10 distinct keys → 10 fetches
        Assert.Equal(10, results.Distinct().Count());
    }
}
