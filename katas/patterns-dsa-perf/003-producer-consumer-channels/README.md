---
id: patterns-dsa-perf/003-producer-consumer-channels
title: "Replace BlockingCollection + TaskCompletionSource with System.Threading.Channels — how and why?"
topic: patterns-dsa-perf
subtopic: concurrency
difficulty: senior
companies: [Microsoft, Razorpay]
tags: [channels, producer-consumer, backpressure, async, concurrent]
estimated_minutes: 30
---

## Problem

```csharp
public sealed class Pipeline
{
    private readonly BlockingCollection<string> _queue = new(boundedCapacity: 100);
    private readonly Task _worker;

    public Pipeline() => _worker = Task.Run(Process);

    public void Enqueue(string msg) => _queue.Add(msg);

    private void Process()
    {
        foreach (var msg in _queue.GetConsumingEnumerable())
            DoWork(msg);
    }
}
```

The service team migrates to `System.Threading.Channels`. You're asked:

1. What's structurally wrong with the `BlockingCollection` code for an async-all-the-way server?
2. Rewrite it using `Channel<T>`. Explain backpressure, cancellation, and graceful shutdown.
3. When does `Channel<T>` beat `ConcurrentQueue<T>` + `SemaphoreSlim`? When is the reverse true?
4. Compare bounded vs unbounded. Which do you pick by default, and why?

## Clarifying Questions

- What's the producer cadence? If bursty, unbounded may OOM you; bounded applies backpressure.
- Is there one consumer or many? Channels scale to multi-consumer; `BlockingCollection` does too but synchronously.
- Does the pipeline need fairness, priority, or ordering guarantees beyond FIFO?
- Is graceful shutdown "drain everything" or "drop unfinished"?

## Solution

```csharp
public sealed class Pipeline : IAsyncDisposable
{
    private readonly Channel<string> _channel;
    private readonly Task _worker;
    private readonly CancellationTokenSource _cts = new();

    public Pipeline(int capacity = 100)
    {
        _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,       // producer awaits when full
            SingleReader = true,                           // we have exactly one worker
            SingleWriter = false                           // many producers ok
        });

        _worker = Task.Run(ConsumeAsync);
    }

    public ValueTask EnqueueAsync(string msg, CancellationToken ct = default)
        => _channel.Writer.WriteAsync(msg, ct);

    public bool TryEnqueue(string msg) => _channel.Writer.TryWrite(msg);

    private async Task ConsumeAsync()
    {
        await foreach (var msg in _channel.Reader.ReadAllAsync(_cts.Token))
            await DoWorkAsync(msg);
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Writer.Complete();          // signal no more writes
        try { await _worker; }                // drain
        catch (OperationCanceledException) { }
        _cts.Dispose();
    }

    private static Task DoWorkAsync(string msg) => Task.CompletedTask;
}
```

## Walkthrough

`BlockingCollection<T>` is a wrapper over `IProducerConsumerCollection<T>` with blocking `Add` / `Take`. Blocking. Not awaitable. On a threadpool-scarce host (ASP.NET Core, background services), parking a thread on `Take` wastes a threadpool thread that could serve requests. With enough queues, the pool deadlocks.

`System.Threading.Channels` is the async replacement:

- `Channel.CreateUnbounded<T>()` — infinite capacity, never blocks producers, can OOM.
- `Channel.CreateBounded<T>(BoundedChannelOptions)` — fixed capacity, producers backpressure when full.

The reader exposes `IAsyncEnumerable<T>` via `ReadAllAsync(ct)`. The writer exposes `WriteAsync` (async, awaits when full) and `TryWrite` (non-blocking, returns `false` when full).

```text
                 Producers                              Consumer(s)
                 ─────────                              ───────────
  await writer.WriteAsync(msg)      ───►  channel  ───►  await foreach (msg in reader.ReadAllAsync(ct))
    - when full (bounded, Wait):
        task parks, no thread held
    - when full (bounded, DropOldest):
        eldest removed, new added
    - writer.Complete() signals EOS
```

**Backpressure.** In bounded mode with `FullMode = Wait`, producers that outpace the consumer `WriteAsync` returns a pending `ValueTask` until space opens. No thread is held; the producer can await. Dropping modes (`DropNewest`, `DropOldest`, `DropWrite`) replace Wait with loss semantics — useful for telemetry where staleness trumps completeness.

**Cancellation.** Both `WriteAsync` and `ReadAllAsync` accept `CancellationToken`. Cancelling the reader token drops the iteration with `OperationCanceledException`; cancelling the writer token aborts a pending write. In the solution, we pass `_cts.Token` to the consumer; dispose cancels and the consumer unwinds.

**Graceful shutdown.** Call `Writer.Complete()` to signal no more items. `ReadAllAsync` yields the remaining items then completes naturally. Use `Writer.TryComplete(ex)` to abort with an exception that surfaces on the reader side.

**Single vs multi reader/writer.** `SingleReader = true` and `SingleWriter = true` let the implementation skip internal synchronisation on the fast path. Set them when you know you have exactly one reader or writer thread — measurable throughput win.

**`Channel<T>` vs `ConcurrentQueue<T>` + `SemaphoreSlim`.**

| Axis            | Channel<T>                    | ConcurrentQueue + SemaphoreSlim        |
| --------------- | ----------------------------- | -------------------------------------- |
| Backpressure    | native                        | build it yourself with the semaphore   |
| Async readers   | `ReadAllAsync(ct)` native     | poll or wire custom TCS                |
| EOS signalling  | `Complete()`                  | no standard way, flag + sentinel value |
| Perf            | competitive; highly optimized | slightly faster on pure sync path      |
| Use when        | async producer / consumer     | pure in-memory sync worker             |

## Tradeoffs

- **Bounded by default.** Unbounded looks simpler but invites OOM under producer bursts. Pick a capacity that matches your consumer's steady-state drain rate with some slack.
- **`SingleReader / SingleWriter` hints** are free correctness-safe perf wins — set them when true.
- **Full-mode choice matters.** `Wait` for backpressure; `DropOldest` for metrics / telemetry where newest wins; `DropWrite` for "best effort, never block".
- **`Channel<T>` doesn't do priority.** For prioritised workloads, build two channels (hi / lo) and a supervisor that reads hi preferentially, or use a real priority queue.

## Alternatives

1. **`ConcurrentQueue<T>` + `AsyncSemaphore`** — DIY backpressure. Works; rebuilds half of `Channel<T>`.
2. **TPL Dataflow (`BufferBlock<T>`, `ActionBlock<T>`)** — richer composition (link blocks, parallelism per block, broadcast). Heavier API surface. Good for pipelines with multiple stages.
3. **`IAsyncEnumerable<T>` directly** — cancellation-aware streaming without a channel, if the producer can yield directly. Loses the many-producers story; no buffering.
4. **Actor frameworks (Orleans, Proto.Actor)** — if you find yourself building many channels between logical entities, actors model them better.

## Follow-up Questions

- Show how to fan out one producer to N consumers, fairly distributed.
- How do you implement a join across two channels (zip pairwise)? What happens if one completes first?
- What's the allocation cost of `WriteAsync` vs `TryWrite` on the bounded-not-full path? (Hint: `ValueTask`.)
- Walk through the internal state machine of a bounded channel when a writer arrives with no available slot.
- When would you prefer `Channel.CreateUnbounded<T>()` over bounded? (Hint: internal telemetry with known bounded producer rate.)

## Common Mistakes

- `CreateUnbounded<T>()` + no backpressure + a producer that's 10× faster than the consumer → OOM in minutes.
- Forgetting to call `Writer.Complete()` on shutdown — consumer never exits its `await foreach`.
- `SingleReader = false` when you actually have one reader — paying sync cost for no reason.
- Mixing `BlockingCollection<T>` and `Channel<T>` on the same worker by "gradual migration" — you get the worst of both.
- Catching `OperationCanceledException` and swallowing it on the consumer — you've masked the shutdown signal and the worker loops forever.
