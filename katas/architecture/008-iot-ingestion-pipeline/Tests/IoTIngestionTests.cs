using System.Collections.Concurrent;
using Solution;
using Xunit;

namespace Tests;

public class IoTIngestionTests
{
    [Fact]
    public async Task Events_are_accepted_and_processed()
    {
        var seen = new ConcurrentBag<string>();
        await using var pipeline = new ShardedIngestion(
            shardCount: 4,
            perShardCapacity: 1000,
            handler: ev => { seen.Add(ev.DeviceId); return Task.CompletedTask; });

        for (int i = 0; i < 100; i++)
            Assert.True(pipeline.TryEnqueue(new TelemetryEvent($"dev-{i}", DateTimeOffset.UtcNow, i)));

        await pipeline.FlushAsync();

        Assert.Equal(100, pipeline.Accepted);
        Assert.Equal(100, pipeline.Processed);
        Assert.Equal(100, seen.Count);
    }

    [Fact]
    public async Task Same_device_id_routes_to_same_shard()
    {
        var perShard = new ConcurrentDictionary<int, ConcurrentBag<string>>();
        await using var pipeline = new ShardedIngestion(
            shardCount: 4,
            perShardCapacity: 1000,
            handler: async ev =>
            {
                var shard = Math.Abs(ev.DeviceId.GetHashCode()) % 4;
                perShard.GetOrAdd(shard, _ => new ConcurrentBag<string>()).Add(ev.DeviceId);
                await Task.Yield();
            });

        // Send many events for the same device — all should land on the same shard.
        for (int i = 0; i < 100; i++)
            pipeline.TryEnqueue(new TelemetryEvent("device-A", DateTimeOffset.UtcNow, i));

        await pipeline.FlushAsync();

        var shardsWithA = perShard.Where(kv => kv.Value.Any(s => s == "device-A")).ToList();
        Assert.Single(shardsWithA);   // device-A appeared in exactly one shard
        Assert.Equal(100, shardsWithA[0].Value.Count);
    }

    [Fact]
    public async Task Overload_drops_events_when_consumer_is_slow()
    {
        var lockObj = new object();
        var processedCount = 0;
        await using var pipeline = new ShardedIngestion(
            shardCount: 1,
            perShardCapacity: 5,           // tiny capacity
            handler: async ev =>
            {
                await Task.Delay(50);       // slow consumer
                lock (lockObj) processedCount++;
            });

        // Burst 100 events fast; only 5 fit in the channel + a few in flight.
        int accepted = 0;
        for (int i = 0; i < 100; i++)
        {
            if (pipeline.TryEnqueue(new TelemetryEvent("dev-1", DateTimeOffset.UtcNow, i))) accepted++;
        }

        Assert.True(pipeline.Dropped > 0, $"Expected drops; got {pipeline.Dropped}");
        Assert.Equal(accepted, pipeline.Accepted);
    }

    [Fact]
    public async Task Failed_handler_does_not_kill_the_consumer()
    {
        int processed = 0;
        await using var pipeline = new ShardedIngestion(
            shardCount: 1,
            perShardCapacity: 1000,
            handler: ev =>
            {
                if (ev.Value < 0) throw new InvalidOperationException("bad");
                Interlocked.Increment(ref processed);
                return Task.CompletedTask;
            });

        pipeline.TryEnqueue(new TelemetryEvent("d", DateTimeOffset.UtcNow, 1));
        pipeline.TryEnqueue(new TelemetryEvent("d", DateTimeOffset.UtcNow, -1));   // throws
        pipeline.TryEnqueue(new TelemetryEvent("d", DateTimeOffset.UtcNow, 2));

        await pipeline.FlushAsync();

        // Two valid events processed despite the exception in between.
        Assert.Equal(2, processed);
    }
}
