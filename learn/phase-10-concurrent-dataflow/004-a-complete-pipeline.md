---
id: "phase-10/004-a-complete-pipeline"
title: "Putting It Together: A Bounded, Cancellable Pipeline"
phase: 10
sequence: 4
difficulty: "advanced"
tags: ["pipeline", "channels", "cancellation", "backpressure", "design"]
prerequisites: ["phase-10/003-throttling-and-rate-limiting"]
estimated_minutes: 16
---

## Concept

This kata assembles the whole track into one shape you will actually deploy: a multi-stage
pipeline where each stage has its own concurrency, the stages are joined by bounded channels,
and the whole thing shuts down cleanly.

```
   source            stage 1              stage 2             sink
  ┌──────┐  chan(8)  ┌────────┐ chan(8)  ┌────────┐ chan(8)  ┌──────┐
  │ read ├──────────►│ parse  ├─────────►│ enrich ├─────────►│ save │
  └──────┘           │  × 4   │          │  × 8   │          │  × 2 │
                     └────────┘          └────────┘          └──────┘
      ▲                                                          │
      └────────────── backpressure propagates upstream ──────────┘
```

Every element has appeared already: bounded channels for backpressure (phase 10),
`Parallel.ForEachAsync` for per-stage concurrency (phase 09), `CancellationToken` threaded
through everything (phase 07), thread-local aggregation instead of shared counters (phase
08), and no blocking calls anywhere (phase 05).

The property that makes it correct is that **the slowest stage sets the rate for the entire
pipeline, automatically**. Nobody measures anything; the bounded buffers do it.

## Key Insight

> Bounded channels between stages mean the slowest stage throttles the whole pipeline without
> any component knowing the others exist.

## Experiment

```csharp
using System.Diagnostics;
using System.Threading.Channels;

static Channel<T> Stage<T>(int capacity = 8) =>
    Channel.CreateBounded<T>(new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.Wait });

using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = cts.Token;

var toParse  = Stage<Raw>();
var toEnrich = Stage<Parsed>();
var toSave   = Stage<Enriched>();

var saved = 0;
var sw = Stopwatch.StartNew();

// --- source ------------------------------------------------------------
var source = Task.Run(async () =>
{
    try
    {
        for (var i = 0; i < 60; i++)
            await toParse.Writer.WriteAsync(new Raw(i, $"value={i * 3}"), ct);
    }
    finally { toParse.Writer.Complete(); }
}, ct);

// --- stage 1: parse, 4 concurrent -------------------------------------
var parse = Task.Run(async () =>
{
    try
    {
        await Parallel.ForEachAsync(
            toParse.Reader.ReadAllAsync(ct),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (raw, token) =>
            {
                await Task.Delay(20, token);
                var value = int.Parse(raw.Payload.Split('=')[1]);
                await toEnrich.Writer.WriteAsync(new Parsed(raw.Id, value), token);
            });
    }
    finally { toEnrich.Writer.Complete(); }
}, ct);

// --- stage 2: enrich, 8 concurrent ------------------------------------
var enrich = Task.Run(async () =>
{
    try
    {
        await Parallel.ForEachAsync(
            toEnrich.Reader.ReadAllAsync(ct),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
            async (p, token) =>
            {
                await Task.Delay(40, token);
                await toSave.Writer.WriteAsync(new Enriched(p.Id, p.Value, p.Value % 2 == 0 ? "even" : "odd"), token);
            });
    }
    finally { toSave.Writer.Complete(); }
}, ct);

// --- sink: save, 2 concurrent (the bottleneck) ------------------------
var sink = Task.Run(async () =>
{
    await Parallel.ForEachAsync(
        toSave.Reader.ReadAllAsync(ct),
        new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct },
        async (e, token) => { await Task.Delay(30, token); Interlocked.Increment(ref saved); });
}, ct);

await Task.WhenAll(source, parse, enrich, sink);

Console.WriteLine($"saved {saved} records in {sw.ElapsedMilliseconds} ms");
Console.WriteLine($"pool threads: {ThreadPool.ThreadCount}, queue depth: {ThreadPool.PendingWorkItemCount}");
Console.WriteLine($"sink was the bottleneck: 60 records / 2 concurrent × 30 ms ≈ {60 / 2 * 30} ms");

record Raw(int Id, string Payload);
record Parsed(int Id, int Value);
record Enriched(int Id, int Value, string Label);
```

## Expected Output

```
saved 60 records in 1014 ms
pool threads: 9, queue depth: 0
sink was the bottleneck: 60 records / 2 concurrent × 30 ms ≈ 900 ms
```

The total is within a few percent of the sink's theoretical minimum. Stages 1 and 2 could
have gone faster and did not, because the bounded channel in front of the sink filled up and
pushed back — with no coordination code anywhere. Fewer than a dozen pool threads carried
sixty records through four concurrent stages.

## Challenge

1. Raise the sink's `MaxDegreeOfParallelism` to 8 and re-run. Which stage becomes the
   bottleneck next, and does the total match its theoretical minimum too?
2. Instrument buffer depth: log `toSave.Reader.Count` every 100 ms from a separate task. A
   consistently full buffer names your bottleneck — this is the metric to export in
   production.
3. Make stage 2 throw on one record. Trace exactly what happens to the other stages, then fix
   the shutdown so a single poison message does not tear down the pipeline.

## Deep Dive

**Where the exception handling has to go.** In the code above, a throw inside a
`Parallel.ForEachAsync` body cancels that stage and propagates out of `Task.WhenAll` — but
the `finally` blocks still call `Complete()`, so downstream stages drain and exit cleanly
rather than hanging. That is the property to preserve: **always `Complete()` the downstream
writer in a `finally`**, or a failure upstream turns into a deadlock downstream. For a poison
message specifically, catch inside the body, log, and continue — a single bad record should
not stop the pipeline.

**Cancellation ordering matters.** Cancelling the token abandons whatever is buffered. For a
graceful drain, stop the *source*, `Complete()` its writer, and let the pipeline finish
naturally — `await sink` will return when the last item is through. Reserve the token for
"stop now, we are shutting down". A `BackgroundService` gets both: `stoppingToken` for hard
stop and its own flag for graceful drain.

**The observability that matters** is buffer depth per stage. It is the direct, real-time
answer to "which stage is the bottleneck" — the stage whose *input* buffer is persistently
full is the one to scale. Export it as a gauge alongside per-stage throughput and you can
capacity-plan without a profiler.

**Where to go from here.** `System.Threading.Tasks.Dataflow` (`TransformBlock`,
`ActionBlock`, `BufferBlock`) provides this shape as a library, with linking, completion
propagation, and bounded capacity built in. For anything crossing a process boundary the
answer is a real broker — the in-memory pipeline is a component of a service, not a
replacement for a queue.

## Common Mistakes

- **Unbounded channels between stages.** No backpressure; memory grows to the speed
  difference.
- **Not completing the writer in a `finally`.** One failure and the downstream stage hangs
  forever.
- **The same `MaxDegreeOfParallelism` everywhere.** Stages have different costs; tune the
  bottleneck.
- **Cancelling for graceful shutdown.** Drops in-flight work. Complete the source instead.
- **No buffer-depth metric.** You are guessing at the bottleneck.
