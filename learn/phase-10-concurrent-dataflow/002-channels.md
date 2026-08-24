---
id: "phase-10/002-channels"
title: "Channels: Producer/Consumer Without Blocking a Thread"
phase: 10
sequence: 2
difficulty: "intermediate"
tags: ["channels", "producer-consumer", "async", "backpressure"]
prerequisites: ["phase-10/001-concurrent-collections"]
estimated_minutes: 14
---

## Concept

`System.Threading.Channels` is the async-native producer/consumer queue. A `Channel<T>` has a
`Writer` and a `Reader`, and both sides are fully asynchronous:

- `await writer.WriteAsync(item)` — completes immediately if there is room; otherwise
  suspends until a slot frees, **without holding a thread**.
- `await foreach (var item in reader.ReadAllAsync())` — yields items as they arrive, and ends
  cleanly when the writer calls `Complete()`.

Two flavours:

- **Unbounded** — every write completes immediately. If the producer outruns the consumer,
  the queue grows until the process dies. This is a memory leak with extra steps.
- **Bounded(capacity)** — writes suspend when full. That suspension *is* backpressure: it
  propagates the consumer's rate back to the producer automatically.

`BoundedChannelFullMode` lets you choose the policy when full: `Wait` (the default, real
backpressure), `DropOldest`, `DropNewest`, or `DropWrite`. For telemetry and metrics,
dropping is usually correct — you would rather lose a sample than slow the request.

## Key Insight

> A bounded channel converts an unbounded memory problem into a bounded throughput problem.
> Unbounded queues do not remove the limit; they just move it to the OOM killer.

:::visual channel-backpressure

## Experiment

```csharp
using System.Diagnostics;
using System.Threading.Channels;

// Bounded: the producer is slowed to the consumer's rate, with no thread blocked.
var channel = Channel.CreateBounded<int>(new BoundedChannelOptions(4)
{
    FullMode = BoundedChannelFullMode.Wait,
    SingleReader = true,
    SingleWriter = true
});

var sw = Stopwatch.StartNew();
var producer = Task.Run(async () =>
{
    for (var i = 0; i < 12; i++)
    {
        var t = sw.ElapsedMilliseconds;
        await channel.Writer.WriteAsync(i);
        Console.WriteLine($"  wrote {i,2} at {sw.ElapsedMilliseconds,4} ms (waited {sw.ElapsedMilliseconds - t} ms)");
    }
    channel.Writer.Complete();
});

var consumer = Task.Run(async () =>
{
    await foreach (var item in channel.Reader.ReadAllAsync())
        await Task.Delay(30);                          // the slow side
});

await Task.WhenAll(producer, consumer);
Console.WriteLine($"done in {sw.ElapsedMilliseconds} ms with {ThreadPool.ThreadCount} pool threads\n");

// Unbounded: the producer never waits, and memory grows without limit.
var unbounded = Channel.CreateUnbounded<byte[]>();
for (var i = 0; i < 20_000; i++) unbounded.Writer.TryWrite(new byte[1024]);
Console.WriteLine($"unbounded queued 20,000 × 1KB with zero backpressure: " +
                  $"{GC.GetTotalMemory(false) / 1024 / 1024} MB live");

// DropOldest: for telemetry, losing a sample beats slowing the caller.
var metrics = Channel.CreateBounded<int>(new BoundedChannelOptions(3)
{
    FullMode = BoundedChannelFullMode.DropOldest
});
for (var i = 0; i < 10; i++) metrics.Writer.TryWrite(i);
metrics.Writer.Complete();
var kept = new List<int>();
await foreach (var m in metrics.Reader.ReadAllAsync()) kept.Add(m);
Console.WriteLine($"DropOldest kept: {string.Join(",", kept)}");
```

## Expected Output

```
  wrote  0 at   14 ms (waited 9 ms)
  wrote  1 at   24 ms (waited 0 ms)
  wrote  2 at   24 ms (waited 0 ms)
  wrote  3 at   24 ms (waited 0 ms)
  wrote  4 at   24 ms (waited 0 ms)
  wrote  5 at   44 ms (waited 20 ms)
  wrote  6 at   74 ms (waited 29 ms)
  wrote  7 at  104 ms (waited 30 ms)
  wrote  8 at  135 ms (waited 31 ms)
  wrote  9 at  166 ms (waited 31 ms)
  wrote 10 at  196 ms (waited 30 ms)
  wrote 11 at  227 ms (waited 31 ms)
done in 381 ms with 3 pool threads

unbounded queued 20,000 × 1KB with zero backpressure: 20 MB live
DropOldest kept: 7,8,9
```

The first few writes were instant — the buffer had room. From then on, every write waited
almost exactly one consumer cycle (~30 ms). The producer self-throttled to the consumer's
rate, on a handful of pool threads, with nothing blocked and no coordination code. And
`DropOldest` kept only the three most recent samples.

## Challenge

1. Switch to `CreateUnbounded` and re-run the first block. All 12 writes complete instantly
   and the total time is unchanged — the work did not get faster, the queue just absorbed it.
   Where did the risk go?
2. Add a `CancellationToken` to both `WriteAsync` and `ReadAllAsync` and cancel mid-run. Which
   exception does each side see, and how do you shut down without losing queued items?
3. Build a three-stage pipeline (parse → enrich → write) with a channel between each stage and
   different `MaxDegreeOfParallelism` per stage. Which stage becomes the bottleneck, and how
   do you see it in the buffer occupancy?

## Deep Dive

`SingleReader = true` and `SingleWriter = true` are real optimisations, not documentation.
They let the channel select an implementation with far less synchronisation — measurably
faster on hot paths. Set them when true; the channel will not check, and lying produces
corruption.

**Graceful shutdown** has a shape worth memorising. `Writer.Complete()` signals end-of-stream,
`Reader.Completion` is a Task that completes when the channel is drained *and* completed. So
a clean shutdown is: stop accepting new work, `Complete()` the writer, then
`await reader.Completion` to let the consumer finish the backlog. Cancelling the consumer's
token instead discards whatever was queued.

**The `IHostedService` pattern** built on this is the standard way to do background work in
ASP.NET Core (and the correct replacement for the fire-and-forget from phase 07): register a
singleton holding a bounded `Channel<WorkItem>`, have request handlers `TryWrite` to it, and
run a `BackgroundService` that reads with `await foreach`, creating a DI scope per item. You
get backpressure, a clean shutdown, per-item scoping, and a queue depth you can export as a
metric.

**Channels versus `IAsyncEnumerable`**: a channel decouples the producer and consumer in
*time* — they run independently and the buffer absorbs rate differences. An async stream is
strictly pull-based: the producer only runs when the consumer asks. Use a channel for fan-in,
fan-out, and rate decoupling; use an async stream for a single lazy sequence.

## Common Mistakes

- **`CreateUnbounded` by default.** You have deferred the failure to an out-of-memory kill.
- **Forgetting `Writer.Complete()`.** The consumer's `await foreach` never ends and shutdown
  hangs.
- **Setting `SingleReader`/`SingleWriter` incorrectly.** Silent corruption.
- **`TryWrite` on a bounded channel without checking the result.** It returns `false` when
  full and your item is gone.
- **One channel for two unrelated workloads.** You have coupled their rates.
