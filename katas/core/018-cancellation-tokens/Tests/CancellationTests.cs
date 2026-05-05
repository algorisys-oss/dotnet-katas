using Solution;
using Xunit;

namespace Tests;

public class CancellationTests
{
    [Fact]
    public async Task Token_aware_method_throws_OperationCanceledException_promptly()
    {
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Cancellation.SlowSumAsync(Enumerable.Range(1, 100).ToArray(), cts.Token));
    }

    [Fact]
    public async Task Method_ignoring_token_runs_to_completion_even_after_cancel()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();   // already cancelled — but this method ignores it
        var result = await Cancellation.SlowSumAsyncIgnoringToken(new[] { 1, 2, 3 }, cts.Token);
        Assert.Equal(6, result);
    }

    [Fact]
    public async Task Linked_token_timeout_cancels_even_when_outer_does_not()
    {
        using var outerCts = new CancellationTokenSource();   // never cancelled
        var nums = Enumerable.Range(1, 100).ToArray();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Cancellation.WithTimeout(nums, outerCts.Token, TimeSpan.FromMilliseconds(60)));
    }

    [Fact]
    public async Task Linked_token_outer_cancel_propagates()
    {
        using var outerCts = new CancellationTokenSource(50);   // outer fires first
        var nums = Enumerable.Range(1, 100).ToArray();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Cancellation.WithTimeout(nums, outerCts.Token, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Successful_completion_when_no_cancel_fires()
    {
        using var cts = new CancellationTokenSource();
        var sum = await Cancellation.SlowSumAsync(new[] { 1, 2, 3, 4 }, cts.Token);
        Assert.Equal(10, sum);
    }

    [Fact]
    public async Task Concurrent_map_cancels_siblings_when_one_fails()
    {
        int callsStarted = 0;
        int cancelObserved = 0;

        Task<int> Item(int i, CancellationToken ct)
        {
            return Task.Run(async () =>
            {
                Interlocked.Increment(ref callsStarted);
                if (i == 2)
                {
                    await Task.Delay(20, ct);
                    throw new InvalidOperationException("boom on 2");
                }
                try
                {
                    await Task.Delay(500, ct);
                    return i;
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref cancelObserved);
                    throw;
                }
            }, ct);
        }

        await Assert.ThrowsAnyAsync<Exception>(() =>
            Cancellation.ConcurrentMapWithMutualCancel(new[] { 1, 2, 3, 4, 5 }, Item, CancellationToken.None));

        Assert.True(cancelObserved >= 1, $"Expected at least one cancellation, observed {cancelObserved}");
    }
}
