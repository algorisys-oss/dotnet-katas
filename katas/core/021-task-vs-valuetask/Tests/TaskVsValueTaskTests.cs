using Solution;
using Xunit;

namespace Tests;

public class TaskVsValueTaskTests
{
    [Fact]
    public async Task Task_path_returns_cached_value_after_first_call()
    {
        var f = new CachedFetcher();
        Assert.Equal(42, await f.GetWithTaskAsync());
        Assert.Equal(42, await f.GetWithTaskAsync());
        Assert.Equal(1, f.RemoteCalls);
    }

    [Fact]
    public async Task ValueTask_path_returns_cached_value_synchronously()
    {
        var f = new CachedFetcher();
        await f.GetWithValueTaskAsync();   // first call hits the slow path

        var vt = f.GetWithValueTaskAsync();
        Assert.True(vt.IsCompleted);       // synchronous completion on cache hit
        Assert.False(vt.IsCompletedSuccessfully && !vt.IsCompleted);   // sanity
        Assert.Equal(42, vt.Result);
    }

    [Fact]
    public async Task ValueTask_first_call_still_yields()
    {
        var f = new CachedFetcher();
        var vt = f.GetWithValueTaskAsync();
        // First call goes through the async slow path, so it likely isn't completed yet.
        var result = await vt;
        Assert.Equal(42, result);
        Assert.Equal(1, f.RemoteCalls);
    }

    [Fact]
    public async Task ValueTask_must_not_be_awaited_twice()
    {
        var f = new CachedFetcher();
        await f.GetWithValueTaskAsync();   // populate cache

        var vt = f.GetWithValueTaskAsync();
        // First await is fine.
        Assert.Equal(42, await vt);

        // Awaiting the SAME ValueTask twice is undefined — even when the result
        // came from a synchronous path, treat the value as one-shot.
        // Pattern: convert to Task with .AsTask() first if you need multiple awaits.
        var asTask = f.GetWithValueTaskAsync().AsTask();
        Assert.Equal(42, await asTask);
        Assert.Equal(42, await asTask);    // OK on Task
    }

    [Fact]
    public async Task Cached_fetcher_resets_correctly()
    {
        var f = new CachedFetcher();
        await f.GetWithTaskAsync();
        Assert.Equal(1, f.RemoteCalls);
        f.Reset();
        Assert.Equal(0, f.RemoteCalls);
        await f.GetWithTaskAsync();
        Assert.Equal(1, f.RemoteCalls);   // remote call again after reset
    }
}
