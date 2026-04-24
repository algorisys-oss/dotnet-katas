using Solution;
using Xunit;

namespace Tests;

public class PipelineTests
{
    [Fact]
    public async Task Processes_every_enqueued_item()
    {
        var sink = new List<string>();
        await using var p = new Pipeline(capacity: 8, handle: m =>
        {
            lock (sink) sink.Add(m);
            return Task.CompletedTask;
        });

        for (var i = 0; i < 20; i++)
            await p.EnqueueAsync($"m{i}");

        await p.DisposeAsync();

        Assert.Equal(20, sink.Count);
    }

    [Fact]
    public async Task Bounded_channel_backpressures_producer_when_consumer_slow()
    {
        var gate = new ManualResetEventSlim();
        await using var p = new Pipeline(capacity: 2, handle: async m =>
        {
            await Task.Run(gate.Wait);
        });

        // Fill the channel
        Assert.True(p.TryEnqueue("a"));
        Assert.True(p.TryEnqueue("b"));

        // This call should NOT complete synchronously — the channel is full and consumer is paused.
        var enqueueTask = p.EnqueueAsync("c").AsTask();
        var won = await Task.WhenAny(enqueueTask, Task.Delay(200));
        Assert.NotEqual(enqueueTask, won);

        gate.Set();
        await enqueueTask;
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Disposal_drains_then_completes_worker()
    {
        int processed = 0;
        await using (var p = new Pipeline(capacity: 16, handle: _ =>
        {
            Interlocked.Increment(ref processed);
            return Task.CompletedTask;
        }))
        {
            for (var i = 0; i < 50; i++)
                await p.EnqueueAsync($"m{i}");
        }
        Assert.Equal(50, processed);
    }
}
