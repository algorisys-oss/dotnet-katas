---
id: "phase-06/001-a-task-is-a-promise"
title: "A Task Is a Promise, Not a Thread"
phase: 6
sequence: 1
difficulty: "beginner"
tags: ["task", "tpl", "concurrency"]
prerequisites: ["phase-05/002-the-thread-pool"]
estimated_minutes: 12
---

## Concept

A `Task` is an object with three things in it: a **state** (Created, Running,
RanToCompletion, Faulted, Canceled), a **result or exception** once it settles, and a **list
of continuations** to run when it does.

That is all. There is no thread inside a `Task`.

Two different kinds of Task look identical from the outside:

- **Delegate tasks** — `Task.Run(() => Work())`. There is a delegate, and it will be queued
  to the thread pool and executed by a worker.
- **Promise tasks** — what `HttpClient.GetAsync` returns. There is *no* delegate and nothing
  to schedule. The Task is a handle that some external completion source — an I/O completion
  port, a timer, another thread — will complete later.

`Task.Delay(1000)` does not occupy a thread for a second; it arms a timer that completes a
promise task. `Task.CompletedTask` is a singleton that is already done.

## Key Insight

> `Task.Run` is how you put work *on* a thread. `Task` itself is how you find out when
> something finished, whether or not a thread was ever involved.

:::visual task-anatomy

## Experiment

```csharp
using System.Diagnostics;

// A promise task: no delegate, no thread.
var tcs = new TaskCompletionSource<int>();
Console.WriteLine($"tcs task status: {tcs.Task.Status}");

_ = Task.Run(async () => { await Task.Delay(100); tcs.SetResult(42); });
Console.WriteLine($"awaited result : {await tcs.Task}");
Console.WriteLine($"final status   : {tcs.Task.Status}");

// A delegate task: queued to the pool.
var work = Task.Run(() => Environment.CurrentManagedThreadId);
Console.WriteLine($"ran on thread  : {await work} (caller is {Environment.CurrentManagedThreadId})");

// Already-completed tasks allocate nothing and complete synchronously.
Console.WriteLine($"CompletedTask  : {Task.CompletedTask.Status}");
Console.WriteLine($"FromResult     : {await Task.FromResult(7)}");
Console.WriteLine($"same instance? : {ReferenceEquals(Task.CompletedTask, Task.CompletedTask)}");

// 10,000 timer-backed tasks — count the threads.
var sw = Stopwatch.StartNew();
await Task.WhenAll(Enumerable.Range(0, 10_000).Select(_ => Task.Delay(100)));
Console.WriteLine($"10,000 delays  : {sw.ElapsedMilliseconds} ms on {ThreadPool.ThreadCount} threads");
```

## Expected Output

```
tcs task status: WaitingForActivation
awaited result : 42
final status   : RanToCompletion
ran on thread  : 6 (caller is 6)
CompletedTask  : RanToCompletion
FromResult     : 7
same instance? : True
10,000 delays  : 136 ms on 13 threads
```

Ten thousand concurrent tasks on a handful of threads, finishing in about the time of one.
No thread waited for any of them; ten thousand timer registrations did.

## Challenge

1. Create a `TaskCompletionSource<int>` and never complete it. `await` it with a
   `Task.WhenAny(tcs.Task, Task.Delay(500))`. Build a reusable `WithTimeout` helper from
   that shape.
2. Call `tcs.SetResult` twice. What happens? Now use `TrySetResult`. When does that
   distinction matter in real code?
3. `Task.Run(() => Task.Delay(1000))` returns `Task<Task>`. Await it and time it — it returns
   almost immediately. Explain, then fix it two ways (`Task.Run` with an async lambda, and
   `.Unwrap()`).

## Deep Dive

`TaskCompletionSource<T>` is the adapter between any callback-based API and `await`. Wrapping
an old `BeginXxx/EndXxx` pair, an event, or a native callback is the same five lines: create
the TCS, register the callback to call `TrySetResult`/`TrySetException`/`TrySetCanceled`,
return `tcs.Task`.

There is one mandatory flag. By default, continuations attached to the TCS's task may run
**synchronously on the thread that calls `SetResult`**. If that thread is a device callback,
a lock holder, or a UI message pump, arbitrary user code now runs there — and can deadlock
it. Always construct with `TaskCreationOptions.RunContinuationsAsynchronously` unless you
have a specific reason not to.

`Task.Status` is worth reading once. `WaitingForActivation` is the normal state of a promise
task; `WaitingToRun` means it is queued to a scheduler; `Created` means someone used the
`Task` constructor and has not called `Start` — which is a pattern you should never use, as
`Task.Run` covers every legitimate case.

## Common Mistakes

- **"Async means it runs on another thread."** For I/O, no thread is involved at all.
- **`new Task(...)` plus `.Start()`.** Legacy; use `Task.Run`.
- **A `TaskCompletionSource` without `RunContinuationsAsynchronously`.** Continuations hijack
  the completing thread.
- **Forgetting `.Unwrap()` on a `Task<Task>`.** You awaited the outer task, which completed
  the instant the inner one was *created*.
