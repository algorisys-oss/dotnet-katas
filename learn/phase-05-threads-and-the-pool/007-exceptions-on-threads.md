---
id: "phase-05/007-exceptions-on-threads"
title: "An Exception on a Thread Takes the Process With It"
phase: 5
sequence: 7
difficulty: "intermediate"
tags: [threads, exceptions, reliability, crash]
prerequisites: ["phase-05/006-the-thread-lifecycle"]
estimated_minutes: 12
---

## Concept

Exception handling is **per-thread**. A `try`/`catch` protects the stack of the thread
executing it, and nothing else. There is no ambient handler, and an exception cannot cross a
thread boundary on its own.

That produces three very different outcomes for the same mistake:

| Where it throws | What happens |
|---|---|
| `new Thread(...)` delegate | unhandled → **the process terminates**, exit code 134 |
| `ThreadPool.QueueUserWorkItem` | unhandled → **the process terminates** |
| `Task.Run` / `async Task` | captured onto the `Task`; process survives |
| `async void` | rethrown on the context or pool → **process terminates** |
| A `Timer` callback | unhandled → **process terminates** |

Since .NET 2.0 an unhandled exception on *any* thread tears down the process. That was a
deliberate change from .NET 1.x, where such exceptions were swallowed and left the program
running in a corrupted state — which is far worse, but far less visible.

`Task` is the exception. Its builder catches everything and stores it on the returned Task,
which is why `Task`-based code fails quietly and `Thread`-based code fails loudly.

## Key Insight

> A `try`/`catch` around `thread.Start()` catches nothing. The only place that can protect a
> thread is the first frame *inside* its delegate.

## Experiment

```csharp
using System.Diagnostics;

// 1. try/catch around Start() protects nothing — the exception is on the OTHER stack.
var caught = "nothing";
var guarded = new Thread(() =>
{
    try { throw new InvalidOperationException("inside"); }
    catch (Exception ex) { caught = ex.Message; }      // the ONLY place this can be caught
}) { IsBackground = true };

try { guarded.Start(); guarded.Join(); }
catch (Exception) { Console.WriteLine("outer catch fired");  }   // never runs
Console.WriteLine($"caught inside the delegate : {caught}");

// 2. A Task captures its exception instead of crashing.
var faulted = Task.Run(() => throw new InvalidOperationException("on a task"));
try { faulted.Wait(200); } catch { }
Console.WriteLine($"task status                : {faulted.Status}");
Console.WriteLine($"task exception             : {faulted.Exception?.InnerException?.Message}");

// 3. A last-chance handler can LOG but cannot recover.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    Console.WriteLine($"last chance: {(e.ExceptionObject as Exception)?.Message} " +
                      $"(terminating: {e.IsTerminating})");

// 4. The safe wrapper every long-lived thread needs.
static Thread SafeThread(string name, Action body, Action<Exception> onError) =>
    new(() => { try { body(); } catch (Exception ex) { onError(ex); } })
        { IsBackground = true, Name = name };

var survived = false;
var w = SafeThread("pump", () => throw new TimeoutException("boom"),
                   ex => { survived = true; Console.WriteLine($"pump failed cleanly: {ex.Message}"); });
w.Start();
w.Join();
Console.WriteLine($"process still running      : {survived}");

// 5. Uncomment to watch the process die. Nothing above can save it.
// new Thread(() => throw new InvalidOperationException("unguarded")) { IsBackground = true }.Start();
// Thread.Sleep(500);
```

## Expected Output

```
caught inside the delegate : inside
task status                : Faulted
task exception             : on a task
pump failed cleanly: boom
process still running      : True
```

`outer catch fired` never printed. The `try` around `guarded.Start()` and `guarded.Join()`
is on a different stack from the exception, so it can never see it — the only frame that
caught anything was the one *inside* the delegate.

The `Task` behaved in the opposite way: it swallowed the throw into `task.Exception` and left
the process running, which is convenient and is also how failures go unnoticed. Neither
default is safe on its own.

## Challenge

1. Uncomment case 5 and run it. The process terminates and your `UnhandledException` handler
   fires with `IsTerminating = true`. Confirm that returning from the handler does *not*
   prevent the exit.
2. Replace the `Thread` in case 5 with `ThreadPool.QueueUserWorkItem`. Same outcome — a pool
   thread is still a thread. Then try `Task.Run` and observe the difference.
3. Write an `async void` method that throws after an `await`, call it, and wait. Explain
   which of the five rows in the table above it lands on, and why `async void` is the one
   `async` shape that can kill you.

## Deep Dive

**`AppDomain.CurrentDomain.UnhandledException` is a notification, not a handler.** By the
time it fires the runtime has already committed to terminating; `e.IsTerminating` will be
`true` and there is no way to veto it. Its job is to get one last structured log line out —
so keep the handler tiny, synchronous, and incapable of throwing. A handler that itself
throws produces a much less useful crash.

The related hooks are worth knowing as a set:

- `AppDomain.UnhandledException` — any thread, terminal, log-only.
- `TaskScheduler.UnobservedTaskException` — a faulted `Task` that nobody awaited, collected
  by the GC. **Not** terminal since .NET 4.5, and easy to miss entirely. Subscribing and
  logging is worth doing in any long-running service.
- `AppDomain.FirstChanceException` — fires for *every* exception before any catch runs.
  Extremely noisy; useful for short diagnostic sessions, never in steady state.

**The design rule** is simply that every long-lived thread's delegate should be a
`try`/`catch` that logs and exits cleanly — the `SafeThread` shape in the experiment. And
in modern code the more important rule is one level up: prefer `Task`, `IHostedService`, or
`BackgroundService`, which give you the try/catch, the cancellation, and the shutdown
participation without you having to remember any of it.

Note the asymmetry this creates. `Task`-based code that swallows failures silently is the
*opposite* failure mode from `Thread`-based code that crashes loudly. Neither is safe by
default — one hides bugs, the other amplifies them — which is why both need an explicit
policy.

## Common Mistakes

- **`try { t.Start(); } catch`.** Protects the *starting* thread, not the started one.
- **An unguarded delegate on a long-lived thread.** One unexpected `NullReferenceException`
  at 3am and the process is gone.
- **Assuming a pool thread is safer.** It is not; `QueueUserWorkItem` crashes the same way.
- **Trying to recover in `UnhandledException`.** You cannot. Log and let it go.
- **Never logging `UnobservedTaskException`.** Real failures disappear with no trace at all.
