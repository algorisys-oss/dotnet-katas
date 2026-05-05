using Solution;
using Xunit;

namespace Tests;

public class BulkheadTests
{
    [Fact]
    public async Task Concurrent_requests_are_capped_at_MaxConcurrency()
    {
        var processor = new BurstAwareOrderProcessor(maxConcurrency: 3, maxQueueDepth: 100);
        int peakActive = 0;

        var tasks = Enumerable.Range(0, 30).Select(i =>
            processor.ProcessAsync($"o{i}", async ct =>
            {
                peakActive = Math.Max(peakActive, processor.Active);
                await Task.Delay(20, ct);
                return $"ok-{i}";
            }, default));

        await Task.WhenAll(tasks);

        Assert.True(peakActive <= 3, $"Peak active was {peakActive}");
        Assert.Equal(30, processor.Accepted);
    }

    [Fact]
    public async Task Bulkhead_sheds_load_when_queue_is_full()
    {
        var processor = new BurstAwareOrderProcessor(maxConcurrency: 1, maxQueueDepth: 2);

        var work = async (CancellationToken ct) => { await Task.Delay(50, ct); return "ok"; };

        // Start 1 in flight (occupies slot), 2 in queue, 7 more attempts shed.
        var attempts = Enumerable.Range(0, 10).Select(_ =>
            Task.Run(async () =>
            {
                try { await processor.ProcessAsync("x", work, default); return "accepted"; }
                catch (InvalidOperationException) { return "shed"; }
            })).ToArray();

        var results = await Task.WhenAll(attempts);

        Assert.Contains("accepted", results);
        Assert.Contains("shed", results);
        Assert.True(processor.Shed > 0, $"Expected at least one shed; got {processor.Shed}");
    }

    [Fact]
    public async Task Excess_requests_succeed_eventually_when_under_queue_depth()
    {
        var processor = new BurstAwareOrderProcessor(maxConcurrency: 2, maxQueueDepth: 50);

        var tasks = Enumerable.Range(0, 20).Select(i =>
            processor.ProcessAsync($"o{i}", async ct =>
            {
                await Task.Delay(10, ct);
                return i;
            }, default));

        var results = await Task.WhenAll(tasks);

        Assert.Equal(20, processor.Accepted);
        Assert.Equal(0, processor.Shed);
    }

    [Fact]
    public async Task Cancellation_releases_slot_for_next_caller()
    {
        var processor = new BurstAwareOrderProcessor(maxConcurrency: 1, maxQueueDepth: 50);

        var ongoing = processor.ProcessAsync("slow", async ct =>
        {
            await Task.Delay(500, ct);
            return "done";
        }, default);

        // Second call should queue. Cancel it.
        using var cts = new CancellationTokenSource();
        var cancelled = processor.ProcessAsync<string>("cancel-me", _ => Task.FromResult("never"), cts.Token);
        cts.CancelAfter(20);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        // The ongoing call should still complete.
        Assert.Equal("done", await ongoing);
    }

    [Fact]
    public async Task Failure_in_work_releases_the_slot()
    {
        var processor = new BurstAwareOrderProcessor(maxConcurrency: 1, maxQueueDepth: 50);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.ProcessAsync<string>("fail", _ => throw new InvalidOperationException("boom"), default));

        // Slot should be released.
        var result = await processor.ProcessAsync("ok", _ => Task.FromResult("worked"), default);
        Assert.Equal("worked", result);
    }
}
