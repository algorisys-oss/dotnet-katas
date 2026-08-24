---
id: "phase-06/002-task-run-and-schedulers"
title: "Who Decides Where a Task Runs"
phase: 6
sequence: 2
difficulty: "intermediate"
tags: ["task", "scheduler", "task-run", "long-running"]
prerequisites: ["phase-06/001-a-task-is-a-promise"]
estimated_minutes: 12
---

## Concept

Every delegate task is handed to a **`TaskScheduler`**, whose one job is to decide where and
when the delegate runs.

- **`TaskScheduler.Default`** is the thread pool. This is what `Task.Run` always uses.
- **A synchronization-context scheduler** (from `TaskScheduler.FromCurrentSynchronizationContext()`)
  posts work to a UI message loop.
- **Custom schedulers** can enforce ordering, a concurrency limit, or thread affinity —
  `ConcurrentExclusiveSchedulerPair` is the useful built-in one.

`Task.Run(f)` is shorthand for
`Task.Factory.StartNew(f, CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default)`.
Every one of those defaults is a deliberate correction of a `StartNew` default that turns
out to be wrong more often than right — which is why the guidance is simply: **use
`Task.Run`; use `StartNew` only for `LongRunning`.**

## Key Insight

> `Task.Run` is `StartNew` with the dangerous defaults fixed: always the pool, never attached
> children, and no accidental `Task<Task>`.

## Experiment

```csharp
Console.WriteLine($"main thread: {Environment.CurrentManagedThreadId}");

// Task.Run understands async lambdas. StartNew does not.
var good = Task.Run(async () => { await Task.Delay(100); return 42; });
Console.WriteLine($"Task.Run   -> {good.GetType().Name}, result {await good}");

var bad = Task.Factory.StartNew(async () => { await Task.Delay(100); return 42; });
Console.WriteLine($"StartNew   -> {bad.GetType().Name}");        // Task<Task<int>>
Console.WriteLine($"unwrapped  -> {await bad.Unwrap()}");

// LongRunning gets a dedicated thread instead of a pool thread.
var pooled = await Task.Run(() => Thread.CurrentThread.IsThreadPoolThread);
var dedicated = await Task.Factory.StartNew(
    () => Thread.CurrentThread.IsThreadPoolThread,
    TaskCreationOptions.LongRunning);
Console.WriteLine($"Task.Run on pool thread   : {pooled}");
Console.WriteLine($"LongRunning on pool thread: {dedicated}");

// A scheduler that serialises everything it is given.
var pair = new ConcurrentExclusiveSchedulerPair();
var order = new System.Collections.Concurrent.ConcurrentQueue<int>();
var tasks = Enumerable.Range(0, 5).Select(i =>
    Task.Factory.StartNew(() => { Thread.Sleep(10); order.Enqueue(i); },
        CancellationToken.None, TaskCreationOptions.None, pair.ExclusiveScheduler));
await Task.WhenAll(tasks);
Console.WriteLine($"exclusive order: {string.Join(",", order)}");
```

## Expected Output

```
main thread: 1
Task.Run   -> UnwrapPromise`1, result 42
StartNew   -> Task`1
unwrapped  -> 42
Task.Run on pool thread   : True
LongRunning on pool thread: False
exclusive order: 0,1,2,3,4
```

`StartNew` handed back a `Task<Task<int>>`. Awaiting it once gives you the *inner task*, not
the result — which means `await bad` completes in microseconds, before the delay has run. In
real code that reads as "my async work never happened".

## Challenge

1. Await `bad` directly (without `Unwrap`) and print the elapsed time. Confirm it returns
   long before 100 ms.
2. Start a task with `TaskCreationOptions.AttachedToParent` inside another `StartNew`. Show
   that the parent does not complete until the child does — then show `Task.Run` refusing to
   participate because of `DenyChildAttach`.
3. Use `pair.ConcurrentScheduler` instead. Do the five items still complete in order? What
   guarantee does the exclusive side actually give you?

## Deep Dive

`ConcurrentExclusiveSchedulerPair` is a reader/writer lock expressed as a scheduler. Work on
the concurrent side runs in parallel with other concurrent work; work on the exclusive side
runs alone. Constructed with a `maxConcurrencyLevel`, it also becomes a clean way to cap
parallelism for a subsystem — a throttle you can hand to a component rather than a
semaphore every caller must remember to take.

`TaskCreationOptions.LongRunning` is a *hint* that the default scheduler implements by
creating a dedicated thread rather than borrowing a pool one. Use it for anything that runs
for the life of the process — a consumer loop, a poller. Do not use it for "this takes 200
ms"; you would be paying thread-creation cost to avoid a queue hop.

The `Task<Task>` hazard generalises. Any API taking an `Action` that you hand an async lambda
turns it into `async void` — the lambda is bound to `Action`, so nobody holds the resulting
Task, exceptions have nowhere to go, and completion is unobservable. Watch for it with
`Timer`, event handlers, `Parallel.ForEach`, and anything taking `Action<T>`.

## Common Mistakes

- **`Task.Factory.StartNew` with an async lambda.** You get `Task<Task>` and silently skip
  the work. Use `Task.Run`.
- **`LongRunning` for short work.** Pays for a thread to save a queue hop.
- **Assuming `Task.Run` runs immediately.** It queues. Under load it waits its turn.
- **`TaskScheduler.FromCurrentSynchronizationContext()` on a pool thread.** There is no
  context there, and it throws.
