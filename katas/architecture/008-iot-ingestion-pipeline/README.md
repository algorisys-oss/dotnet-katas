---
id: architecture/008-iot-ingestion-pipeline
title: "Ingest 1M IoT events per second: partitioning, backpressure, sharded consumers"
topic: architecture
subtopic: scalability
difficulty: senior
companies: []
tags: [iot, ingestion, channel, partition, backpressure, scalability]
estimated_minutes: 25
---

## Problem

Architect-level question:

> "Your system needs to ingest 1 million IoT telemetry events per second. Outline the ingestion and processing architecture."

Build a `ShardedIngestion` pipeline:

- Events route to N partitions by device id hash.
- Each partition has its own bounded `Channel<T>` and dedicated consumer task.
- Bounded capacity → predictable memory.
- Drop-on-overload to shed load.
- Per-event handler failures don't kill the consumer.

## Clarifying Questions

- 1M events/sec sustained, or peak? Affects fixed vs auto-scaling capacity.
- Per-event work: fast (write to time-series DB) or slow (run ML inference)? Affects shard count.
- Acceptable to drop events under overload, or must everything be persisted?
- Required end-to-end latency: sub-second or minutes?
- Per-device ordering required? (Yes for many IoT use cases: affects routing.)

## Solution

```csharp
public class ShardedIngestion : IAsyncDisposable
{
    private readonly Channel<TelemetryEvent>[] _shards;
    private readonly Task[] _consumers;

    public ShardedIngestion(int shardCount, int perShardCapacity, Func<TelemetryEvent, Task> handler)
    {
        _shards = new Channel<TelemetryEvent>[shardCount];
        _consumers = new Task[shardCount];
        for (int i = 0; i < shardCount; i++)
        {
            _shards[i] = Channel.CreateBounded<TelemetryEvent>(new BoundedChannelOptions(perShardCapacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true
            });
            _consumers[i] = Task.Run(() => ConsumeAsync(_shards[i].Reader, handler, ct));
        }
    }

    public bool TryEnqueue(TelemetryEvent ev)
    {
        var shard = _shards[Math.Abs(ev.DeviceId.GetHashCode()) % ShardCount];
        return shard.Writer.TryWrite(ev);    // false → dropped
    }
}
```

## Walkthrough

### Why sharding for ingestion

A single channel + single consumer is trivially fast (millions of items/sec for `Channel<T>` itself), but the **handler** is rarely fast enough. Database writes, network calls, or CPU-bound work dominate. One handler thread = throughput bound by handler latency.

Sharding parallelises the handler:

```text
Without shards:                  With N shards:
   ┌─────────┐                    ┌──┬──┬──┬──┬─...
   │  Queue  │                    │  │  │  │  │
   └─────────┘                    └──┴──┴──┴──┴─...
        │                          │  │  │  │
        ↓                          ↓  ↓  ↓  ↓
   [ Consumer ]                  [ N parallel consumers ]
```

For a handler that takes 1ms to write to InfluxDB, one consumer caps at 1000 events/sec. 1000 consumers cap at 1M events/sec. The math is brutal but linear: pick shard count to match throughput target.

### Why hash by device id

Routing by device id keeps **per-device events ordered within their shard**. Device A's events all land on shard 7; shard 7 processes them in receive order. Across devices, no ordering guarantee, but per-device ordering matters for IoT (state machines, deltas).

If you routed randomly, two events from device A could land on different shards and process out of order: a sensor's "DOOR_OPEN" event arriving after "DOOR_CLOSED" because shards run at different speeds.

### Bounded channels: backpressure with shed-load

```csharp
new BoundedChannelOptions(perShardCapacity)
{
    FullMode = BoundedChannelFullMode.DropWrite,
    SingleReader = true
}
```

`DropWrite` means: when the channel is full, `TryWrite` returns false; the new event is dropped. Other policies:

- `Wait`: `WriteAsync` awaits until space frees. Producer pays the wait time.
- `DropOldest`: kicks out the oldest queued item to make room.
- `DropNewest` (without rejecting the writer): drops the newest *queued* item (not the one being written). Subtle.

For IoT, `DropWrite` (return-false-to-producer) is usually right: producers can decide what to do (retry, persist locally, drop). `DropOldest` is right when freshness matters more than completeness (latest sensor reading is what matters; drop the stale one).

The kata's `Overload_drops_events_when_consumer_is_slow` test demonstrates: with capacity 5 and a slow consumer, a burst of 100 events sees most dropped.

### Single reader optimisation

`SingleReader = true` tells the channel implementation that exactly one task reads from it: enables a faster code path internally. Don't lie about this; concurrent readers on a `SingleReader = true` channel produce undefined behaviour.

`SingleWriter` is similar but rarely true for ingestion (many producers).

### Consumer fault tolerance

```csharp
await foreach (var ev in reader.ReadAllAsync(ct))
{
    try { await handler(ev); Interlocked.Increment(ref _processed); }
    catch { /* log + DLQ */ }
}
```

The inner try/catch is **mandatory**. Without it, a single bad event (malformed JSON, downstream timeout) throws out of the `await foreach` and the consumer task ends. The shard goes silent forever; events pile up; eventually the channel hits capacity and starts dropping.

The kata's `Failed_handler_does_not_kill_the_consumer` test verifies: throwing on one event → next events still processed.

### Where to put the per-event work

Two patterns inside the handler:

1. **Synchronous (simple)**: handler does the DB write directly. Throughput = N shards × 1/handler_latency.
2. **Pipelined.** Handler enqueues into another channel that batches writes (10k events per insert). Vastly higher throughput but more latency.

For 1M events/sec, **batching is mandatory**. Per-event SQL `INSERT` tops out at ~10k/sec on most DBs. Batched writes (10k rows per insert via TVP / `COPY`) hit 100k+. Time-series DBs like InfluxDB / TimescaleDB handle 1M inserts/sec when batched.

```csharp
// Inside the handler: accumulate, flush periodically.
async Task BatchHandler(TelemetryEvent ev)
{
    _localBatch.Add(ev);
    if (_localBatch.Count >= 1000 || _stopwatch.Elapsed > TimeSpan.FromSeconds(1))
    {
        await _db.BulkInsertAsync(_localBatch);
        _localBatch.Clear();
        _stopwatch.Restart();
    }
}
```

### Where this hits its limit, and what's next

Single-process .NET tops out at ~500k-1M events/sec depending on handler. For higher loads:

- **Horizontal scale.** N processes, each running M shards. Coordinate sharding via consistent hashing (so adding a process redistributes minimally).
- **Pre-aggregate at the edge.** IoT gateways batch and pre-process locally; cloud receives summarised events.
- **Dedicated event streams.** Kafka, EventHub, Pulsar accept millions of events/sec out of the box. The shard pattern then runs on the *consumer* side per partition.

The .NET `ShardedIngestion` is the right shape for **mid-scale** (10k–500k events/sec). Beyond that, you're using Kafka or a cloud event broker, and the kata pattern applies inside each consumer group instance.

### Real-world stack

For 1M events/sec:

```text
[ Devices ]           ──→   [ Edge gateway ]    ──→   [ Kafka / EventHub ]    ──→   [ Consumer fleet ]
   millions                  HTTP / MQTT bulk          partitioned by device      sharded per pod
                             auth + batch + compress    long-lived retention       per-shard handlers
                                                                                    ↓
                                                                              [ TimescaleDB / Influx ]
                                                                                    ↓
                                                                              [ ML / Alerting ]
```

The kata models the **consumer-side shard pattern**: what runs inside each container. Edge gateways and Kafka are infrastructure choices outside the .NET layer.

### When to *not* shard

- **Low rate** (< 1k events/sec): single channel + handler is fine.
- **Strict global ordering required.** Sharding sacrifices it. Use a single consumer or a totally-ordered log.
- **Per-event work dominates wallclock**: 100ms handler × 100 shards = 10 events/sec/shard = 1k events/sec total. The handler is the bottleneck; sharding doesn't fix it. Optimise the handler first (batch, async, parallel writes inside).

## Tradeoffs

Sharding buys handler parallelism, and that is the only thing it buys. `Channel<T>` moves millions of items a second on one core, so the queue is never the bottleneck; the handler is. A 1 ms InfluxDB write caps one consumer at 1,000 events/sec, so 1M/sec needs 1,000 of them. If the handler takes 100 ms, a hundred shards get you 1,000 events/sec total and shard count was never the problem. Fix the handler first, usually by batching inside it, then set shard count from target divided by per-handler throughput.

Hash routing trades global ordering for per-device ordering, which is the trade IoT actually wants. Device A's events all land on shard 7 and process in receive order; nothing orders A against B. Random routing lets `DOOR_OPEN` arrive after `DOOR_CLOSED` because two shards drained at different speeds. If you need total ordering, you cannot shard at all.

Bounded capacity converts an unbounded memory risk into a defined data loss. `shardCount × perShardCapacity` is the whole queue footprint, known at startup, and the price of that guarantee is `TryWrite` returning false when a shard fills. Which policy fits depends on what the data means. `DropWrite` hands the decision back to the producer, which can retry or buffer locally. `DropOldest` is right when only the newest sensor reading matters. `Wait` pushes backpressure onto the producer and is wrong for a device that cannot slow down.

The try/catch inside the consumer loop is not defensive style. It is the difference between losing one event and losing a shard. An exception escaping `await foreach` ends that consumer task permanently: nothing restarts it, the channel fills, and that slice of your device fleet drops every event from then on, quietly.

Fixed shard count is a deliberate simplification with a real cost. Rebalancing at runtime means migrating per-device ordering guarantees between consumers mid-flight, which is hard enough that most production systems choose a count once and scale out with consistent hashing instead. It also caps one process at roughly 500k events/sec. Past that the answer is Kafka or Event Hubs, and this pattern moves inside each consumer-group instance rather than disappearing.

## Alternatives

1. **`Parallel.ForEachAsync`** with concurrency control: simpler for one-shot processing, no streaming.
2. **`BlockingCollection<T>`**: pre-Channel pattern. Use Channels in new code.
3. **Apache Kafka / Azure Event Hubs / AWS Kinesis.** Managed event streams; shard-per-partition built in.
4. **`System.Threading.Tasks.Dataflow`**: actor-style pipelines with per-block parallelism. More complex than channels but more powerful.
5. **`OpenTelemetry` collectors.** For IoT-shaped telemetry, OTel SDK + collector handles batching + transport.

## Follow-up Questions

- A device sends 1k events/sec. All hash to the same shard. Is that fine? (Depends on shard's handler throughput.)
- Adding shards from 4 to 8: what happens to in-flight work and to per-device ordering?
- 1 % of events fail with transient errors. How do you retry without blocking the shard?
- The handler writes to a DB that's now slow. The shard fills, drops start. What's your alert?
- For exactly-once processing, what changes?

## Common Mistakes

- **Unbounded channels.** Under burst, OOM.
- **No try/catch in the consumer loop.** One bad event stops the shard forever.
- **Random routing instead of hash.** Loses per-device ordering.
- **One handler instance shared across shards.** Synchronisation issues. Each shard owns its handler / batch state.
- **Sharding without batching.** Handler latency still dominates; throughput stays bound.
- **No metrics on dropped events.** Silent loss in production.
