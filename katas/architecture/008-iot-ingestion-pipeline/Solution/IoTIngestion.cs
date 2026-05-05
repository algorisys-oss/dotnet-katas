using System.Threading.Channels;

namespace Solution;

public sealed record TelemetryEvent(string DeviceId, DateTimeOffset Ts, double Value);

// Sharded ingestion: events are routed to one of N partitions by device id hash.
// Each partition has its own bounded channel + consumer task. This bounds
// memory per partition and enables parallel processing.
public class ShardedIngestion : IAsyncDisposable
{
    private readonly Channel<TelemetryEvent>[] _shards;
    private readonly Task[] _consumers;
    private readonly CancellationTokenSource _cts = new();
    private long _accepted;
    private long _dropped;
    private long _processed;

    public int ShardCount { get; }
    public int PerShardCapacity { get; }
    public long Accepted => Interlocked.Read(ref _accepted);
    public long Dropped => Interlocked.Read(ref _dropped);
    public long Processed => Interlocked.Read(ref _processed);

    public ShardedIngestion(int shardCount, int perShardCapacity, Func<TelemetryEvent, Task> handler)
    {
        ShardCount = shardCount;
        PerShardCapacity = perShardCapacity;
        _shards = new Channel<TelemetryEvent>[shardCount];
        _consumers = new Task[shardCount];

        for (int i = 0; i < shardCount; i++)
        {
            _shards[i] = Channel.CreateBounded<TelemetryEvent>(new BoundedChannelOptions(perShardCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,        // TryWrite returns false at capacity → caller sheds
                SingleReader = true,                            // per-shard reader is unique
                SingleWriter = false                            // many producers
            });
            // Capture the local reader to avoid loop-variable closure bug.
            var reader = _shards[i].Reader;
            _consumers[i] = Task.Run(() => ConsumeAsync(reader, handler, _cts.Token));
        }
    }

    public bool TryEnqueue(TelemetryEvent ev)
    {
        var shard = _shards[Math.Abs(ev.DeviceId.GetHashCode()) % ShardCount];
        if (shard.Writer.TryWrite(ev))
        {
            Interlocked.Increment(ref _accepted);
            return true;
        }
        Interlocked.Increment(ref _dropped);
        return false;
    }

    private async Task ConsumeAsync(ChannelReader<TelemetryEvent> reader, Func<TelemetryEvent, Task> handler, CancellationToken ct)
    {
        try
        {
            await foreach (var ev in reader.ReadAllAsync(ct))
            {
                try
                {
                    await handler(ev);
                    Interlocked.Increment(ref _processed);
                }
                catch
                {
                    // Real implementation: log + DLQ. Don't let one bad event kill the consumer.
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async Task FlushAsync()
    {
        // Mark all writers complete so consumers exit when drained.
        foreach (var shard in _shards) shard.Writer.TryComplete();
        await Task.WhenAll(_consumers);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await Task.WhenAll(_consumers); } catch { }
        _cts.Dispose();
    }
}
