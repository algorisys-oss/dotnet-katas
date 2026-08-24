---
id: "phase-05/009-when-a-dedicated-thread-is-right"
title: "When a Dedicated Thread Is Still the Right Answer"
phase: 5
sequence: 9
difficulty: "advanced"
tags: [threads, thread-pool, long-running, stack-size]
prerequisites: ["phase-05/008-timers-and-periodic-work"]
estimated_minutes: 13
---

## Concept

Eight katas of "use the pool, use `Task`, use async" leaves an obvious question: is
`new Thread(...)` ever correct?

Yes, in four cases — all of which share the property that the work is **not a work item**:

1. **A loop that runs for the life of the process.** A message pump, a device poller, a
   consumer draining a queue. Parking it on a pool thread permanently removes that thread
   from a pool sized for short work items.
2. **Work that must block.** Some native or legacy API only offers a blocking call. Better to
   own a thread and block it than to starve the pool (kata 002).
3. **A non-default stack.** `new Thread(body, maxStackSize)` is the only way to get one.
   Deeply recursive parsers occasionally need it; pool threads are fixed at 1 MB.
4. **Thread affinity.** COM STA components, and some UI and driver APIs, require every call
   to arrive on the same specific thread. The pool cannot promise that.

`TaskCreationOptions.LongRunning` is the `Task`-shaped version of case 1: the default
scheduler implements the hint by creating a dedicated thread instead of borrowing a pool one,
so you get a `Task` handle for a thread you effectively own.

Everything else — anything short, bursty, or already asynchronous — belongs on the pool.

## Key Insight

> The pool is optimised for many short items. A thread that never returns is not a work item,
> and putting it on the pool permanently shrinks the pool by one.

## Experiment

```csharp
using System.Diagnostics;

Console.WriteLine($"cores = {Environment.ProcessorCount}\n");

// 1. LongRunning gets a dedicated thread; Task.Run borrows a pool thread.
var pooled = await Task.Run(() => Thread.CurrentThread.IsThreadPoolThread);
var dedicated = await Task.Factory.StartNew(() => Thread.CurrentThread.IsThreadPoolThread,
    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
Console.WriteLine($"Task.Run    on a pool thread : {pooled}");
Console.WriteLine($"LongRunning on a pool thread : {dedicated}");

// 2. A dedicated consumer loop with cooperative shutdown — the canonical shape.
var queue = new System.Collections.Concurrent.BlockingCollection<int>(boundedCapacity: 8);
var consumed = 0;
var consumer = new Thread(() =>
{
    try { foreach (var item in queue.GetConsumingEnumerable()) { consumed++; Thread.SpinWait(200); } }
    catch (Exception ex) { Console.WriteLine($"consumer died: {ex.Message}"); }
}) { IsBackground = true, Name = "consumer" };
consumer.Start();

var sw = Stopwatch.StartNew();
for (var i = 0; i < 5_000; i++) queue.Add(i);
queue.CompleteAdding();                                  // the shutdown signal
Console.WriteLine($"\nconsumer joined: {consumer.Join(5000)}, consumed {consumed:N0} in {sw.ElapsedMilliseconds} ms");

// 3. Stack size is settable only on a dedicated thread.
static int Depth(int n) => n > 200_000 ? n : Depth(n + 1);
var reached = 0;
var deep = new Thread(() => { try { reached = Depth(0); } catch (StackOverflowException) { } },
                      maxStackSize: 16 * 1024 * 1024) { IsBackground = true };
deep.Start();
deep.Join();
Console.WriteLine($"16 MB stack reached depth {reached:N0} (a 1 MB pool thread would not)");

// 4. Naming costs nothing and shows up in every dump and debugger.
Console.WriteLine($"\ncurrent thread name : {Thread.CurrentThread.Name ?? "<unnamed>"}");
Console.WriteLine($"consumer name       : {consumer.Name}");
```

## Expected Output

```
cores = 12

Task.Run    on a pool thread : True
LongRunning on a pool thread : False

consumer joined: True, consumed 5,000 in 127 ms
16 MB stack reached depth 200,001 (a 1 MB pool thread would not)

current thread name : .NET Long Running Task
consumer name       : consumer
```

`LongRunning` really did produce a thread outside the pool — that is the whole difference
between the two calls, and it is why a `while (true)` loop belongs on one.

The consumer shows the canonical shape: a dedicated background thread, a bounded queue, and
`CompleteAdding()` as the shutdown signal so `GetConsumingEnumerable()` ends the `foreach`
normally rather than being interrupted.

The stack case is the one with no alternative. 16 MB let the recursion reach 200,001 frames;
a pool thread's fixed 1 MB would have taken the process down long before that, because
`StackOverflowException` cannot be caught.

(The `current thread name` line reads `.NET Long Running Task` because the top-level `await`
in step 1 resumed this code on the dedicated thread it created — an accidental but honest
illustration that an `await` continuation lands wherever the scheduler put it.)

## Challenge

1. Replace the dedicated consumer with `Task.Run(() => foreach (...))` and start twelve of
   them on an eight-core machine. Watch `ThreadPool.ThreadCount`, then explain what you have
   done to every other user of the pool.
2. Rewrite case 2 with `Channel<T>` and an `await foreach` consumer (phase 10). It needs no
   dedicated thread at all — which of the four justifying cases did the rewrite remove?
3. Set `maxStackSize` to 256 KB and re-run case 3. The process dies rather than throwing:
   `StackOverflowException` cannot be caught in .NET Core. Why does that make stack depth an
   architectural constraint rather than an error-handling one?

## Deep Dive

**`LongRunning` is a hint, not a contract.** It is interpreted by the *scheduler*, and only
the default one honours it by creating a thread. A custom `TaskScheduler` is free to ignore
it. If you need the guarantee, use `new Thread(...)` and expose a `TaskCompletionSource` for
callers to await — that gives you a real thread and an awaitable handle.

**Thread priority is weaker than it looks.** The OS ages priorities to prevent starvation, so
a `Highest` thread does not reliably preempt others, and priority-based correctness produces
bugs that only reproduce on a differently-loaded machine. `ProcessorAffinity` is worse:
pinning a thread to a core can help a measured, isolated hot loop and will usually fight the
OS scheduler everywhere else. Both are last resorts with a benchmark attached.

**Apartment state** is the one genuinely non-negotiable case.
`thread.SetApartmentState(ApartmentState.STA)` must be set before `Start()`, cannot be
changed afterwards, and is required by COM components and some Office/shell interop. Pool
threads are always MTA, so STA work *must* have its own thread — and, because the component
requires the *same* thread every time, usually its own message-pumping loop as well. This is
the one place where a hand-rolled single-threaded scheduler is still standard practice.

**The decision, compressed:** short work → pool. Async I/O → `await`, no thread. Long loop →
dedicated thread or `LongRunning`. Must block → dedicated thread. Needs affinity or a big
stack → dedicated thread, and there is no alternative.

## Common Mistakes

- **A `while (true)` loop via `Task.Run`.** You have taken a pool thread out of circulation
  for the life of the process.
- **`LongRunning` for work measured in milliseconds.** You paid thread-creation cost to save
  a queue hop.
- **Tuning with `Priority` or `ProcessorAffinity` instead of fixing the algorithm.**
- **Assuming a bigger stack fixes deep recursion.** `StackOverflowException` is uncatchable
  and kills the process; the real fix is an explicit stack or an iterative rewrite.
- **A dedicated thread with no name.** Anonymous stacks in a dump cost you an hour.
