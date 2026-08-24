---
id: "phase-11/002-reading-a-hang"
title: "Reading a Hang"
phase: 11
sequence: 2
difficulty: "advanced"
tags: ["diagnostics", "hang", "deadlock", "starvation", "dumps"]
prerequisites: ["phase-11/001-measuring-properly", "phase-07/003-synchronization-context-and-deadlocks"]
estimated_minutes: 15
---

## Concept

A hang is a service that is up, accepting connections, and not answering. There is no
exception, no crash, and no stack trace in the log. It is the hardest .NET production problem
and it has a small number of causes, distinguishable by two numbers.

| Symptom | CPU | Thread pool queue | Cause |
|---|---|---|---|
| Latency climbing over seconds | ~0% | growing | **thread-pool starvation** (phase 05) |
| Frozen instantly, never recovers | ~0% | flat | **deadlock** (phase 07/08) |
| Pegged, no progress | 100% | flat | **infinite loop** or corrupted collection (phase 05) |
| Long freezes, then bursts | spiky | flat | **GC pauses** (phase 04) |
| Latency climbing, memory climbing | ~0% | flat | **unbounded queue / leak** (phase 10) |

The diagnostic path is the same in all cases: get the two numbers from counters, then take a
dump and read the stacks.

## Key Insight

> Starvation and deadlock look identical from outside — both are idle and unresponsive. The
> thread-pool queue length tells them apart: starvation's queue grows, a deadlock's does not.

## Experiment

```csharp
using System.Diagnostics;

// A monitor thread — deliberately NOT a pool thread, so starvation cannot silence it.
var stop = new CancellationTokenSource();
var monitor = new Thread(() =>
{
    var proc = Process.GetCurrentProcess();
    while (!stop.IsCancellationRequested)
    {
        Console.WriteLine($"  [monitor] pool threads={ThreadPool.ThreadCount,3}  " +
                          $"queue={ThreadPool.PendingWorkItemCount,4}  " +
                          $"gen0={GC.CollectionCount(0),3}  " +
                          $"heap={GC.GetTotalMemory(false) / 1024,6:N0} KB");
        Thread.Sleep(300);
    }
}) { IsBackground = true };
monitor.Start();

static async Task<int> IoAsync() { await Task.Delay(300); return 1; }

Console.WriteLine("== phase 1: healthy async ==");
await Task.WhenAll(Enumerable.Range(0, 1_000).Select(_ => IoAsync()));
Console.WriteLine($"   1,000 concurrent awaits finished on {ThreadPool.ThreadCount} threads");

Console.WriteLine("== phase 2: sync-over-async — watch the queue ==");
var sw = Stopwatch.StartNew();
var done = new CountdownEvent(1_000);
for (var i = 0; i < 1_000; i++)
    ThreadPool.QueueUserWorkItem(_ => { _ = IoAsync().Result; done.Signal(); });
done.Wait();
Console.WriteLine($"   took {sw.ElapsedMilliseconds} ms for work that should take ~300 ms");

stop.Cancel();
Thread.Sleep(400);

Console.WriteLine("""

    To read this in production:
      dotnet-counters monitor -p <pid> --counters System.Runtime
      dotnet-stack report -p <pid>
      dotnet-dump collect -p <pid>
      dotnet-dump analyze core_dump
        > clrthreads              # how many, and what state
        > clrstack -all           # every managed stack
        > syncblk                 # who owns which lock
        > dumpheap -stat          # what is on the heap
    """);
```

## Expected Output

```
== phase 1: healthy async ==
  [monitor] pool threads=  0  queue=   0  gen0=  0  heap=    65 KB
  [monitor] pool threads=  0  queue=   0  gen0=  0  heap=   371 KB
   1,000 concurrent awaits finished on 12 threads
== phase 2: sync-over-async — watch the queue ==
  [monitor] pool threads= 34  queue= 967  gen0=  0  heap=   712 KB
  [monitor] pool threads= 41  queue= 957  gen0=  0  heap=   768 KB
  [monitor] pool threads= 47  queue= 928  gen0=  0  heap=   816 KB
  [monitor] pool threads= 51  queue= 910  gen0=  0  heap=   848 KB
  [monitor] pool threads= 55  queue= 878  gen0=  0  heap=   880 KB
  [monitor] pool threads= 59  queue= 847  gen0=  0  heap=   912 KB
  [monitor] pool threads= 62  queue= 827  gen0=  0  heap=   944 KB
  [monitor] pool threads= 65  queue= 800  gen0=  0  heap=   968 KB
  [monitor] pool threads= 68  queue= 767  gen0=  0  heap=   992 KB
...
  dotnet-dump collect -p <pid>
  dotnet-dump analyze core_dump
    > clrthreads              # how many, and what state
    > clrstack -all           # every managed stack
    > syncblk                 # who owns which lock
    > dumpheap -stat          # what is on the heap
```

That is starvation, live. Phase 1 put a thousand concurrent operations through twelve
threads in about 300 ms. Phase 2 ran the *same* thousand operations with `.Result` instead of
`await`: the queue jumps to ~970 and drains at a crawl while the thread count climbs, one
small batch at a time, into the seventies and beyond. Nothing threw. CPU stayed near zero.
The only two numbers that told you anything were the queue length and the thread count.

## Challenge

1. Run phase 2 with `ThreadPool.SetMinThreads(200, 200)` first. It completes in ~300 ms.
   Explain why that is a mitigation and not a fix, in terms of what each of the 200 threads is
   doing.
2. Build the single-threaded-context deadlock from phase 07 kata 3. Watch the monitor: the
   queue stays flat and the thread count does not grow. Contrast the signature with
   starvation.
3. Install `dotnet-counters` and `dotnet-dump`, attach to this process during phase 2, and
   find the blocked stacks yourself. Confirm they all sit in `Task.Result`.

## Deep Dive

**The dump commands that answer the question**, in order of usefulness:

- `clrthreads` — count and state. Dozens of threads in a `PreemptiveGCDisabled` wait is the
  starvation signature.
- `clrstack -all` — every managed stack. Starvation shows a wall of *identical* stacks ending
  in `Task.Result` or `Monitor.Wait`. A deadlock shows two or three *different* stacks, each
  waiting on something another one holds.
- `syncblk` — lock ownership. This is what turns "thread 12 is waiting" into "thread 12 is
  waiting for the lock thread 7 holds", which is the actual answer.
- `dumpheap -stat` — for a leak, sort by size; then `gcroot` on a suspicious instance shows
  *why* it is still alive.

**The prevention checklist** is the whole track condensed:

- Never `.Result` / `.Wait()` / `.GetAwaiter().GetResult()` on server code (phase 05, 07).
- Never `lock` around a call you do not control (phase 08).
- Always bound queues and channels (phase 10).
- Always pass a `CancellationToken` and honour it (phase 07).
- Always take locks in a consistent global order (phase 08).
- Export `threadpool-queue-length`, gen 2 count, and per-stage buffer depth as metrics, and
  alert on them *before* the hang.

The last one is the difference between a five-minute diagnosis and a five-hour one. Every
failure mode in this track has a counter that moves before users notice.

## Common Mistakes

- **Restarting the process and moving on.** The dump is the evidence, and it is gone.
- **Reading the log for an exception.** Hangs do not throw.
- **Assuming high CPU.** Starvation and deadlock both sit near zero.
- **Monitoring from a pool thread.** A starved pool cannot run your monitor either.
- **Raising `MinThreads` and calling it fixed.** You have hidden the symptom at a megabyte of
  stack per thread.
