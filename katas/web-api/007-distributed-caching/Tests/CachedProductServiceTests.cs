using Microsoft.Extensions.Caching.Memory;
using Solution;
using Xunit;

namespace Tests;

public class CachedProductServiceTests
{
    private static IMemoryCache NewCache() => new MemoryCache(new MemoryCacheOptions());

    [Fact]
    public async Task First_call_hits_repo_second_call_serves_from_cache()
    {
        var repo = new FakeRepository { DelayMs = 0 };
        var svc = new CachedProductService(repo, NewCache());

        var p1 = await svc.GetAsync(1);
        var p2 = await svc.GetAsync(1);

        Assert.Equal(1, repo.CallCount);   // only one repo call across both
        Assert.Equal(p1.Id, p2.Id);
    }

    [Fact]
    public async Task Different_keys_each_hit_the_repo_once()
    {
        var repo = new FakeRepository { DelayMs = 0 };
        var svc = new CachedProductService(repo, NewCache());

        await svc.GetAsync(1);
        await svc.GetAsync(2);
        await svc.GetAsync(2);
        await svc.GetAsync(3);

        Assert.Equal(3, repo.CallCount);
    }

    [Fact]
    public async Task Naive_cache_suffers_stampede_under_concurrent_first_access()
    {
        var repo = new FakeRepository { DelayMs = 50 };   // slow first call
        var svc = new NaiveCachedProductService(repo, NewCache());

        // Fire 50 concurrent requests for the same uncached key.
        var tasks = Enumerable.Range(0, 50).Select(_ => svc.GetAsync(42)).ToArray();
        await Task.WhenAll(tasks);

        // Without protection, every concurrent request that started before the
        // first response was cached will hit the repo.
        Assert.True(repo.CallCount > 1, $"Expected stampede with multiple repo calls, got {repo.CallCount}");
    }

    [Fact]
    public async Task Stampede_protected_cache_collapses_concurrent_misses_to_one_call()
    {
        var repo = new FakeRepository { DelayMs = 50 };
        var svc = new CachedProductService(repo, NewCache());

        var tasks = Enumerable.Range(0, 50).Select(_ => svc.GetAsync(42)).ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(1, repo.CallCount);   // only one repo hit despite 50 callers
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        var repo = new FakeRepository { DelayMs = 5_000 };
        var svc = new CachedProductService(repo, NewCache());
        using var cts = new CancellationTokenSource(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.GetAsync(1, cts.Token));
    }
}
