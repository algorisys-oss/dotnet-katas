---
id: "phase-05/001-what-a-thread-costs"
title: "What a Thread Actually Costs"
phase: 5
sequence: 1
difficulty: "beginner"
tags: ["threads", "concurrency", "scheduling"]
prerequisites: ["phase-00/001-from-csharp-to-machine-code"]
estimated_minutes: 12
---

## Concept

A managed `Thread` is a thin wrapper over an OS thread. Creating one means:

- **Reserving 1 MB of stack** by default on Windows and Linux x64. Reserved, not committed —
  but it is address space, and it commits as the thread goes deeper.
- **A kernel object**, a thread ID, and an entry in the scheduler's run queue.
- **Roughly 50–150 µs** of setup, which is ten to a hundred thousand times the cost of a
  method call.

Then there is the ongoing cost. Only one thread per core can run at a time. More runnable
threads than cores means the OS **time-slices**, and every switch flushes registers, may
flush TLB entries, and evicts the L1/L2 cache lines the incoming thread will not use. Past
a certain point, adding threads makes a CPU-bound program *slower* while every counter still
looks busy.

Two distinctions to nail down now:

- **Concurrency** — dealing with more than one thing at a time. Can happen on one thread.
- **Parallelism** — doing more than one thing at a time. Needs more than one core.
- **Foreground threads** keep the process alive; **background threads** (`IsBackground = true`,
  and every thread-pool thread) do not.

## Key Insight

> Threads are not units of work; they are expensive, scarce execution resources. Above core
> count they stop adding throughput and start subtracting it.

## Experiment

```csharp
using System.Diagnostics;

Console.WriteLine($"processor count: {Environment.ProcessorCount}");

var sw = Stopwatch.StartNew();
var threads = new Thread[100];
for (var i = 0; i < threads.Length; i++)
{
    threads[i] = new Thread(() => Thread.Sleep(1)) { IsBackground = true };
    threads[i].Start();
}
foreach (var t in threads) t.Join();
Console.WriteLine($"100 dedicated threads : {sw.ElapsedMilliseconds} ms");

sw.Restart();
var done = new CountdownEvent(100);
for (var i = 0; i < 100; i++)
    ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1); done.Signal(); });
done.Wait();
Console.WriteLine($"100 pooled work items : {sw.ElapsedMilliseconds} ms");

// A thread knows things about itself.
var t2 = new Thread(() =>
{
    Console.WriteLine($"  managed id  : {Environment.CurrentManagedThreadId}");
    Console.WriteLine($"  pool thread : {Thread.CurrentThread.IsThreadPoolThread}");
    Console.WriteLine($"  background  : {Thread.CurrentThread.IsBackground}");
});
t2.Start();
t2.Join();
```

## Expected Output

```
processor count: 12
100 dedicated threads : 18 ms
100 pooled work items : 14 ms
  managed id  : 117
  pool thread : False
  background  : False
```

Both finish quickly, but they pay for different things. The dedicated version created and
destroyed a hundred OS threads — a megabyte of stack reserved and released a hundred times —
to perform a hundred milliseconds of sleeping. The pool version reused threads it already
had. Scale the count up (challenge 1) and the two diverge sharply, because thread creation is
a per-thread cost that the pool pays once for the whole process.

## Challenge

1. Raise the count to 2,000 and watch memory in Task Manager or `htop`. Estimate MB per
   thread from the delta and compare to the 1 MB reservation.
2. Make one thread foreground (`IsBackground = false`) with a `Thread.Sleep(10_000)` body and
   return from `Main` immediately. Does the process exit? Now flip it to background.
3. Run a CPU-bound loop on 1, 2, 4, 8, 16, and 64 threads and plot total throughput against
   `Environment.ProcessorCount`. Find the knee.

## Deep Dive

`Thread.Sleep(0)` yields only to a thread of equal priority on the same core, and returns
immediately if there is none. `Thread.Yield()` yields to any thread on the same core.
`Thread.Sleep(1)` actually parks and, on Windows, waits for the next scheduler tick —
historically ~15.6 ms unless the timer resolution has been raised. All three appear in
spin-wait code and all three mean different things; `SpinWait` exists so you do not have to
choose.

Thread **priority** is far weaker than it looks. The OS ages priorities to prevent
starvation, so a `Highest`-priority thread does not reliably preempt others, and relying on
priority for correctness produces bugs that only appear on a differently-loaded machine.

The reason `Thread` is still the right choice occasionally: a long-running, dedicated loop
that should never occupy a pool thread — a message pump, a device poller, a custom
scheduler. For that, `new Thread(...) { IsBackground = true }` is correct, and
`Task.Factory.StartNew(..., TaskCreationOptions.LongRunning)` is the Task-shaped equivalent.

## Common Mistakes

- **`new Thread` per work item.** You have written your own bad thread pool.
- **Using thread count as a throughput dial.** Past core count on CPU work, it goes backwards.
- **Forgetting `IsBackground = true`.** A foreground thread keeps the process alive after
  `Main` returns.
- **Confusing concurrency with parallelism.** A single-threaded async server handles ten
  thousand concurrent connections with no parallelism at all.
