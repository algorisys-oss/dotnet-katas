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
    public async Task TryEnqueue_returns_false_when_channel_full_and_consumer_blocked()
    {
        var block = new TaskCompletionSource();
        await using var p = new Pipeline(capacity: 1, handle: _ => block.Task);

        // First item is taken by the consumer, which then blocks on `block`.
        // Subsequent writes fill the channel; one of them reports full.
        p.TryEnqueue("first");
        await Task.Delay(50);                 // give consumer a chance to read "first"

        bool sawFull = false;
        for (int i = 0; i < 10; i++)
        {
            if (!p.TryEnqueue($"x{i}")) { sawFull = true; break; }
        }
        Assert.True(sawFull);

        block.SetResult();                    // unblock consumer; drain cleanly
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
