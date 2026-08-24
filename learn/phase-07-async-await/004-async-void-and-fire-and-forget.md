---
id: "phase-07/004-async-void-and-fire-and-forget"
title: "async void, and How to Fire and Forget Safely"
phase: 7
sequence: 4
difficulty: "intermediate"
tags: ["async", "async-void", "exceptions", "background-work"]
prerequisites: ["phase-07/003-synchronization-context-and-deadlocks"]
estimated_minutes: 13
---

## Concept

`async void` compiles, and it is almost always a bug. Compared to `async Task` it loses three
things at once:

- **You cannot await it.** There is no Task, so nobody can know when it finished.
- **You cannot catch its exceptions.** `AsyncVoidMethodBuilder` has no Task to fault, so it
  rethrows the exception on the `SynchronizationContext` — or, with no context, on a
  **thread-pool thread, where it crashes the process**.
- **You cannot compose it.** No `WhenAll`, no timeout, no cancellation observation.

The single legitimate use is an **event handler**, because the delegate signature is
`void`. Even there, the handler body should be a try/catch around a call to an `async Task`
method.

The related hazard is silent: passing an async lambda to a parameter typed `Action`. The
lambda is bound to `Action`, so it becomes `async void`, and nothing about the call site
warns you.

## Key Insight

> An unhandled exception in an `async void` method has nowhere to go, so it goes to the
> process. `async Task` puts it on the Task, where someone can find it.

:::visual async-void-exception

## Experiment

```csharp
using System.Diagnostics;

static async void FireAndForgetVoid()
{
    await Task.Delay(20);
    throw new InvalidOperationException("nobody can catch me");
}

static async Task FireAndForgetTask()
{
    await Task.Delay(20);
    throw new InvalidOperationException("but you can catch me");
}

// 1. Cannot be caught. (Left commented — it would terminate the process.)
// try { FireAndForgetVoid(); } catch { Console.WriteLine("never reached"); }

// 2. The Task version is catchable.
try { await FireAndForgetTask(); }
catch (InvalidOperationException ex) { Console.WriteLine($"caught: {ex.Message}"); }

// 3. Discarding a Task also loses the exception — but safely.
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    Console.WriteLine($"UNOBSERVED: {e.Exception.InnerException?.Message}");
    e.SetObserved();
};
_ = FireAndForgetTask();
await Task.Delay(100);
GC.Collect();
GC.WaitForPendingFinalizers();
await Task.Delay(50);

// 4. The safe fire-and-forget shape.
static void SafeFireAndForget(Func<Task> work, Action<Exception> onError) =>
    _ = Task.Run(async () => { try { await work(); } catch (Exception ex) { onError(ex); } });

SafeFireAndForget(FireAndForgetTask, ex => Console.WriteLine($"handled: {ex.Message}"));
await Task.Delay(100);

// 5. The silent trap: an async lambda bound to Action.
static void TakesAction(Action a) => a();
var sw = Stopwatch.StartNew();
TakesAction(async () => { await Task.Delay(500); Console.WriteLine("  lambda finished"); });
Console.WriteLine($"TakesAction returned after {sw.ElapsedMilliseconds} ms — it did not wait");
await Task.Delay(600);
```

## Expected Output

```
caught: but you can catch me
UNOBSERVED: but you can catch me
handled: but you can catch me
TakesAction returned after 4 ms — it did not wait
  lambda finished
```

Case 5 is the one that bites in real code: `TakesAction` returned immediately because the
lambda became `async void`. Any cleanup after the call — disposing a scope, closing a
transaction — happens while the lambda is still running.

## Challenge

1. Uncomment case 1 and run it. The process terminates. Add
   `AppDomain.CurrentDomain.UnhandledException` and confirm you can log it but not recover.
2. Write `static async Task Handler(object? s, EventArgs e)` and try to subscribe it to a
   normal event. Read the compile error, then write the correct `async void` wrapper with a
   try/catch.
3. `System.Threading.Timer` takes a `TimerCallback` (a void delegate). Write a timer that runs
   async work correctly — including preventing overlapping runs.

## Deep Dive

For real background work in a server, none of the above is the right answer.
`_ = Task.Run(...)` has no lifecycle: shutdown will not wait for it, nothing restarts it if
it dies, and it has no DI scope — so resolving a scoped `DbContext` inside it throws or,
worse, uses a disposed one.

Use `IHostedService` / `BackgroundService`, which participates in graceful shutdown via
`stoppingToken`. For work triggered *per request* that must outlive the response, the correct
shape is a queue: the request writes to a `Channel<T>`, and a `BackgroundService` drains it
with its own DI scope per item. That gives you backpressure, observability, and a clean
shutdown — none of which fire-and-forget has.

The reason `async void` behaves this way is visible in the builders. `AsyncTaskMethodBuilder`
has `SetException(e)`, which faults the Task. `AsyncVoidMethodBuilder` has no Task, so its
`SetException` calls `SynchronizationContext.Post` with a delegate that rethrows — or
`ThreadPool.QueueUserWorkItem` if there is no context. An exception thrown from a pool work
item is unhandled, and unhandled exceptions terminate .NET Core processes.

## Common Mistakes

- **`async void` on anything but an event handler.** Unobservable and uncatchable.
- **An async lambda passed where an `Action` is expected.** Silent `async void`.
- **`_ = SomethingAsync()` in a request handler.** No scope, no shutdown safety, exceptions
  vanish.
- **An `async void` event handler with no try/catch.** One throw takes the process down.
