---
id: "phase-05/002-the-thread-pool"
title: "The Thread Pool, and How It Starves"
phase: 5
sequence: 2
difficulty: "intermediate"
tags: ["thread-pool", "starvation", "blocking", "concurrency"]
prerequisites: ["phase-05/001-what-a-thread-costs"]
estimated_minutes: 16
---

## Concept

The thread pool exists so you never create a thread per work item. It keeps a set of worker
threads and a queue of work, and it owns the decision of how many threads exist.

Two things about that decision cause almost every production incident involving it:

1. **The minimum is roughly `Environment.ProcessorCount`.** Below that count, a new thread
   is created immediately on demand.
2. **Above the minimum, injection is rate-limited.** A hill-climbing algorithm watches
   throughput and adds *about one thread every 500 ms* while the queue is not draining.

That rate limit is deliberate: it stops a burst of queued work from spawning a thousand
threads. But it means that if you **block** pool threads — `.Result`, `.Wait()`,
`Task.Run(...).GetAwaiter().GetResult()`, a `lock` held across I/O — the pool cannot
recover quickly. Every queued item, including the continuations that would *unblock* the
blocked threads, waits behind a queue that only grows.

The symptom is unmistakable once you have seen it: latency climbs from milliseconds to
seconds to minutes, CPU is near zero, no exception is logged, and the service is not
technically down.

## Key Insight

> Blocking a pool thread does not just cost that thread. It costs every item behind it,
> because relief arrives at roughly two new threads per second.

:::visual thread-pool

## Experiment

```csharp
using System.Diagnostics;

ThreadPool.GetMinThreads(out var minW, out var minIo);
ThreadPool.GetMaxThreads(out var maxW, out _);
Console.WriteLine($"min workers = {minW}, max workers = {maxW}, cores = {Environment.ProcessorCount}");

static async Task<int> FakeIoAsync() { await Task.Delay(200); return 1; }

const int Items = 500;

// Blocking version: each work item holds a pool thread hostage for 200 ms.
var sw = Stopwatch.StartNew();
var blocking = new CountdownEvent(Items);
for (var i = 0; i < Items; i++)
    ThreadPool.QueueUserWorkItem(_ => { _ = FakeIoAsync().Result; blocking.Signal(); });
blocking.Wait();
Console.WriteLine($"{Items} BLOCKING items : {sw.ElapsedMilliseconds,6} ms  " +
                  $"(threads now: {ThreadPool.ThreadCount})");

// Async version: no thread is held during the wait.
sw.Restart();
await Task.WhenAll(Enumerable.Range(0, Items).Select(_ => FakeIoAsync()));
Console.WriteLine($"{Items} ASYNC items    : {sw.ElapsedMilliseconds,6} ms  " +
                  $"(threads now: {ThreadPool.ThreadCount})");
```

## Expected Output

```
min workers = 12, max workers = 32767, cores = 12
500 BLOCKING items :   5368 ms  (threads now: 88)
500 ASYNC items    :    206 ms  (threads now: 88)
```

Five hundred operations that each take 200 ms should take a little over 200 ms if they
overlap. The async version does exactly that. The blocking version took **more than five
seconds** — twenty-five times longer, for identical work. The first twelve ran immediately,
one per core; the remaining 488 waited while the pool injected threads gradually rather than
all at once. Note the thread count at the end: the pool grew to *eighty-seven* threads to
chew through a backlog the async version handled on twelve.

## Challenge

1. Call `ThreadPool.SetMinThreads(200, 200)` before the blocking run. It gets much faster —
   explain precisely why, and then explain why this is a mitigation and not a fix.
2. Print `ThreadPool.PendingWorkItemCount` every 200 ms from a dedicated (non-pool) thread
   during the blocking run. Watch the queue build and drain.
3. Replace `FakeIoAsync().Result` with `FakeIoAsync().GetAwaiter().GetResult()`. Does
   anything improve? What does that tell you about which part is actually the problem?

## Deep Dive

Since .NET 6 the pool is implemented in managed code (`PortableThreadPool`) and its behaviour
is configurable via `runtimeconfig.json` — `System.Threading.ThreadPool.MinThreads` and
`MaxThreads`. Raising the minimum is the standard emergency mitigation for a starving
service, and it is genuinely useful while you fix the blocking. It is not a fix: you are
paying a megabyte of stack per thread to paper over code that should not have been blocking.

The pool actually maintains **two levels of queue**. There is one global queue, plus a
per-thread **local queue** used when a pool thread queues more work — a `Task` continuation
scheduled from a pool thread goes into that thread's local queue. Local queues are LIFO
(better cache locality: the work you just created is likely still hot) and are drained by
their owner, with **work stealing** from the tail when a worker runs dry. This is why the
execution order of queued work is not FIFO and must never be relied on.

**Diagnosing starvation** in production: `dotnet-counters monitor --counters System.Runtime`
and watch `threadpool-queue-length` climbing while `cpu-usage` stays low. That combination —
long queue, idle CPU — is starvation and essentially nothing else. Then
`dotnet-dump analyze` with `clrstack -all` will show a wall of threads parked in
`Monitor.Wait` or `WaitOne` inside `Task.Result`, and the stack above that names your bug.

## Common Mistakes

- **`.Result` / `.Wait()` anywhere in server code.** The single most common cause of .NET
  production hangs.
- **`Task.Run(() => SomethingAsync()).Result` to "make async sync".** You have now consumed
  two pool threads instead of one and still block.
- **Long-running CPU work via `Task.Run`.** It occupies a pool thread indefinitely. Use
  `TaskCreationOptions.LongRunning` or a dedicated thread.
- **Assuming max threads is the limit that matters.** It is 32,767. The limit that bites is
  the *injection rate* above the minimum.
- **Sync-over-async in a library.** You have imposed starvation on every caller.
