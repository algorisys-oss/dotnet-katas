---
id: "phase-07/003-synchronization-context-and-deadlocks"
title: "SynchronizationContext, ConfigureAwait, and the Classic Deadlock"
phase: 7
sequence: 3
difficulty: "advanced"
tags: ["async", "deadlock", "configureawait", "synchronizationcontext"]
prerequisites: ["phase-07/002-the-state-machine"]
estimated_minutes: 15
---

## Concept

When an `await` suspends, the awaiter asks: *is there a `SynchronizationContext.Current`?*

- **Yes** — capture it, and when the operation completes, `Post` the continuation to it. On a
  WPF/WinForms UI thread that means "resume on the UI thread". On classic ASP.NET it meant
  "resume with the request context".
- **No** — schedule the continuation on the thread pool. This is the case in ASP.NET Core,
  console apps, and worker services, all of which deliberately install no context.

`ConfigureAwait(false)` says "do not capture; resume anywhere."

Now the deadlock. A thread that owns a context calls an async method and **blocks** on
`.Result`:

1. The async method suspends at an `await` and captures the context.
2. The calling thread blocks in a kernel wait — it is no longer pumping the context's queue.
3. The operation completes and posts the continuation to that queue.
4. Nothing drains the queue, so the continuation never runs, so the Task never completes, so
   `.Result` never returns.

A perfect cycle, with no exception and no CPU usage.

## Key Insight

> The deadlock needs three ingredients: a `SynchronizationContext`, a blocking wait, and a
> captured continuation. Remove any one and it disappears — but the one worth removing is
> the blocking wait.

:::visual sync-context-deadlock

## Experiment

```csharp
using System.Diagnostics;

static async Task<int> WorkAsync(bool configureAwaitFalse)
{
    if (configureAwaitFalse) await Task.Delay(50).ConfigureAwait(false);
    else                     await Task.Delay(50);
    return 42;
}

static void RunOnContext(bool configureAwaitFalse)
{
    var ctx = new SingleThreadContext();
    using var cts = new CancellationTokenSource();
    var thread = new Thread(() =>
    {
        SynchronizationContext.SetSynchronizationContext(ctx);
        var sw = Stopwatch.StartNew();
        try
        {
            var result = WorkAsync(configureAwaitFalse).Result;     // BLOCKING
            Console.WriteLine($"  ConfigureAwait(false)={configureAwaitFalse}: got {result} in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { Console.WriteLine($"  threw {ex.GetType().Name}"); }
        cts.Cancel();
    }) { IsBackground = true };

    thread.Start();
    if (!thread.Join(2000)) Console.WriteLine($"  ConfigureAwait(false)={configureAwaitFalse}: DEADLOCKED (gave up after 2s)");
    cts.Cancel();
}

Console.WriteLine("blocking on .Result from a thread that owns a context:");
RunOnContext(configureAwaitFalse: false);
RunOnContext(configureAwaitFalse: true);

Console.WriteLine($"\ncontext on a pool thread: {(SynchronizationContext.Current?.ToString() ?? "<null>")}");
await Task.Run(() => Console.WriteLine(
    $"context inside Task.Run:  {(SynchronizationContext.Current?.ToString() ?? "<null>")}"));

// A minimal single-threaded context: exactly the shape a UI thread has.
sealed class SingleThreadContext : SynchronizationContext
{
    private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> _queue = new();
    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));
    public void Pump(CancellationToken ct)
    {
        foreach (var (d, s) in _queue.GetConsumingEnumerable(ct)) d(s);
    }
}
```

## Expected Output

```
blocking on .Result from a thread that owns a context:
  ConfigureAwait(false)=False: DEADLOCKED (gave up after 2s)
  ConfigureAwait(false)=True: got 42 in 55 ms

context on a pool thread: <null>
context inside Task.Run:  <null>
```

Identical code, one word different, and the first one hangs forever. Note the last two lines:
in a console app or ASP.NET Core there is no context at all — which is why this deadlock is
much rarer than it used to be, and why library code that omits `ConfigureAwait(false)` still
mostly works today.

## Challenge

1. Change `.Result` to `await` and make the enclosing method async. Does the deadlock survive?
   This is the actual fix.
2. Put `ConfigureAwait(false)` on only *some* awaits in a chain of three async methods. Find
   the minimum set that avoids the deadlock, and explain why it is the innermost one that
   matters.
3. In a WPF or WinForms app, `await` inside a button handler and then touch a control. Now add
   `ConfigureAwait(false)` and touch it again. What exception, and why?

## Deep Dive

**In ASP.NET Core, `ConfigureAwait(false)` is a no-op** — there is no `SynchronizationContext`
to capture, deliberately removed in the rewrite precisely to kill this class of bug. It costs
essentially nothing to write, so library authors still add it: a library cannot know whether
its caller is a WPF app.

The rules that follow are simple:

- **Library code**: use `ConfigureAwait(false)` on every await. You do not know your caller.
- **Application code with a UI**: *omit* it when the continuation touches UI state — you want
  to resume on the UI thread. Add it for the work in between.
- **ASP.NET Core application code**: it makes no difference. Consistency is the only argument.

The deeper lesson is that `ConfigureAwait(false)` treats the symptom. The disease is
**blocking on async code**, and it causes thread-pool starvation (phase 05) even where no
context exists and no deadlock is possible. `.Result`, `.Wait()`,
`.GetAwaiter().GetResult()`, and `Task.WaitAll` are all the same mistake wearing different
hats. "Async all the way up" is not stylistic advice; it is how you avoid two distinct
production failure modes with one rule.

## Common Mistakes

- **`.Result` in a constructor or property.** Constructors cannot be async — use an async
  factory method, not a blocking call.
- **`ConfigureAwait(false)` then touching the UI.** You explicitly asked to be off the UI
  thread; the control access throws.
- **Adding `ConfigureAwait(false)` and calling the deadlock fixed.** The blocking call is
  still starving your pool.
- **Assuming ASP.NET Core is immune to everything.** No deadlock, but starvation is alive
  and well.
