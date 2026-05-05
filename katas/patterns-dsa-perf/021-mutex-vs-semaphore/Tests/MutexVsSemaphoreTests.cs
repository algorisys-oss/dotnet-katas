using Solution;
using Xunit;

namespace Tests;

public class MutexVsSemaphoreTests
{
    [Fact]
    public async Task SemaphoreSlim_caps_concurrency_at_max()
    {
        var pool = new ConnectionPool(maxConcurrent: 3);

        var tasks = Enumerable.Range(0, 20).Select(i =>
            pool.ExecuteAsync(async ct =>
            {
                await Task.Delay(20, ct);
                return i;
            })).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(0, pool.CurrentInUse);          // all released
        Assert.True(pool.Peak <= 3, $"Peak was {pool.Peak} > 3");
    }

    [Fact]
    public async Task SemaphoreSlim_returns_results_correctly()
    {
        var pool = new ConnectionPool(maxConcurrent: 2);
        var values = new[] { 10, 20, 30 };

        var tasks = values.Select(v =>
            pool.ExecuteAsync(_ => Task.FromResult(v * 2))).ToArray();

        var results = await Task.WhenAll(tasks);
        Assert.Equal(new[] { 20, 40, 60 }, results.OrderBy(x => x));
    }

    [Fact]
    public async Task SemaphoreSlim_releases_on_exception()
    {
        var pool = new ConnectionPool(maxConcurrent: 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pool.ExecuteAsync<int>(_ => throw new InvalidOperationException("boom")));

        // Failure path released the permit; the next call can proceed without timeout.
        var result = await pool.ExecuteAsync(_ => Task.FromResult(42));
        Assert.Equal(42, result);
        Assert.Equal(0, pool.CurrentInUse);
    }

    [Fact]
    public async Task SemaphoreSlim_observes_cancellation()
    {
        var pool = new ConnectionPool(maxConcurrent: 1);

        // Hold the only permit.
        var hold = pool.ExecuteAsync(async ct =>
        {
            await Task.Delay(500, ct);
            return 1;
        });

        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pool.ExecuteAsync(_ => Task.FromResult(2), cts.Token));

        await hold;
    }

    [Fact]
    public void Mutex_acquires_and_releases()
    {
        var name = $"kata-mutex-{Guid.NewGuid():N}";

        Assert.True(MutexDemo.TryAcquireNamedMutex(name, TimeSpan.FromSeconds(1), out var m));
        m!.ReleaseMutex();
        m.Dispose();
    }
}
