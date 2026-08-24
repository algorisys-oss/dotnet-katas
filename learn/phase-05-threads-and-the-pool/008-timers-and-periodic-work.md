---
id: "phase-05/008-timers-and-periodic-work"
title: "Timers, and Which Thread Runs Your Callback"
phase: 5
sequence: 8
difficulty: "intermediate"
tags: [threads, timers, periodictimer, reentrancy]
prerequisites: ["phase-05/007-exceptions-on-threads"]
estimated_minutes: 13
---

## Concept

.NET ships several types called `Timer` and they behave differently in ways that matter:

| Type | Callback runs on | Overlaps if slow? | Async-friendly |
|---|---|---|---|
| `System.Threading.Timer` | a **thread-pool** thread | **yes** — reentrant | callback is `void` → `async void` |
| `System.Timers.Timer` | pool thread (or a UI control) | yes, unless `AutoReset=false` | no |
| `PeriodicTimer` (.NET 6+) | **your** `await` continuation | **no** — you pull each tick | yes, by design |

The reentrancy row is the one that bites. `System.Threading.Timer` fires on a schedule, not
on completion: set it to every second, let one callback take three seconds, and you have
three overlapping callbacks touching the same state. Nothing warns you.

`PeriodicTimer` inverts the control flow. Instead of the timer calling you, you `await
timer.WaitForNextTickAsync()` in a loop. A tick that arrives while you are still working is
simply skipped — overlap becomes structurally impossible, and the loop body is ordinary
async code with ordinary `try`/`catch` and cancellation.

## Key Insight

> `System.Threading.Timer` fires on a schedule and will happily run your callback
> concurrently with itself. `PeriodicTimer` is pulled, so a tick you are too busy to take is
> dropped instead of overlapped.

## Experiment

```csharp
using System.Diagnostics;

// 1. System.Threading.Timer re-enters when the callback is slower than the period.
var concurrent = 0; var peak = 0; var fired = 0;
var sw = Stopwatch.StartNew();

using (var t = new Timer(_ =>
{
    var now = Interlocked.Increment(ref concurrent);
    int old; while ((old = Volatile.Read(ref peak)) < now && Interlocked.CompareExchange(ref peak, now, old) != old) { }
    Interlocked.Increment(ref fired);
    Thread.Sleep(120);                       // slower than the 40 ms period
    Interlocked.Decrement(ref concurrent);
}, null, dueTime: 0, period: 40))
{
    Thread.Sleep(500);
}
Console.WriteLine($"Threading.Timer  : fired {fired}x, PEAK CONCURRENT CALLBACKS = {peak}");

// 2. PeriodicTimer cannot overlap: you pull the next tick when you are ready.
var ticks = 0; var peak2 = 0; var concurrent2 = 0;
using var cts = new CancellationTokenSource(500);
using var periodic = new PeriodicTimer(TimeSpan.FromMilliseconds(40));
try
{
    while (await periodic.WaitForNextTickAsync(cts.Token))
    {
        var now = Interlocked.Increment(ref concurrent2);
        if (now > peak2) peak2 = now;
        ticks++;
        await Task.Delay(120);               // same slow body
        Interlocked.Decrement(ref concurrent2);
    }
}
catch (OperationCanceledException) { }
Console.WriteLine($"PeriodicTimer    : ran {ticks}x, peak concurrent = {peak2} (ticks were dropped, not queued)");

// 3. The callback runs on a POOL thread, not the one that created the timer.
Console.WriteLine($"\ncreating thread  : pool={Thread.CurrentThread.IsThreadPoolThread}");
var seen = new TaskCompletionSource<bool>();
using (var probe = new Timer(_ => seen.TrySetResult(Thread.CurrentThread.IsThreadPoolThread), null, 0, Timeout.Infinite))
    Console.WriteLine($"callback thread  : pool={await seen.Task}");
```

## Expected Output

```
Threading.Timer  : fired 13x, PEAK CONCURRENT CALLBACKS = 4
PeriodicTimer    : ran 4x, peak concurrent = 1 (ticks were dropped, not queued)

creating thread  : pool=True
callback thread  : pool=True
```

**Four callbacks running at once**, from a timer you configured with a single period, on
state you probably assumed was touched by one thread at a time. The callback takes 120 ms and
the period is 40 ms, so `System.Threading.Timer` starts a new one every 40 ms regardless of
whether the last has finished.

`PeriodicTimer` ran the *same* slow body four times in the same window with a peak of one.
The ticks it could not take were dropped, not queued — so it can fall behind, but it can
never overlap.

The last pair is the other thing to notice: the callback runs on a **pool** thread, whichever
thread created the timer. Anything the callback touches is therefore shared state, and
anything it blocks on is a pool thread you have taken out of circulation.

## Challenge

1. Guard case 1 against reentrancy with a `SemaphoreSlim(1,1)` and `Wait(0)` — skip the tick
   if the previous one is still running. Confirm `peak` drops to 1, then argue whether
   *skipping* or *queueing* is the behaviour you actually want.
2. Throw from inside the `System.Threading.Timer` callback. What happens to the process?
   (Re-read the previous kata.) Now throw inside the `PeriodicTimer` loop body and compare.
3. Dispose the `Timer` while a callback is mid-flight. Read the docs for
   `Timer.Dispose(WaitHandle)` and explain what the overload is for.

## Deep Dive

**The `async void` trap is unavoidable with `System.Threading.Timer`.** Its callback is a
`TimerCallback`, which returns `void`, so an `async` lambda passed to it becomes `async
void` — unobservable, uncatchable, and process-killing on failure (previous kata). There is
no clean fix within that API; the callback has to be synchronous, or start work it does not
await. `PeriodicTimer` exists largely because of this.

**Disposal is genuinely racy.** `Timer.Dispose()` returns immediately and does not wait for
an in-flight callback, so a callback can run *after* dispose and touch state you have already
torn down. `Dispose(WaitHandle notifyObject)` signals the handle once all callbacks have
finished — the only way to be sure. `PeriodicTimer` sidesteps this too: `Dispose()` makes the
pending `WaitForNextTickAsync` return `false`, the loop exits normally, and there is no
callback in flight to race with.

**Timer resolution is not a guarantee.** The period is a *minimum*, and a busy or starved
thread pool will delay callbacks arbitrarily — a periodic timer is a common early casualty
of the starvation from kata 002. If you need a tick to represent real elapsed time, measure
with a `Stopwatch` inside the callback rather than counting ticks.

**For real background work**, none of these is the right top-level answer. A
`BackgroundService` whose `ExecuteAsync` runs a `PeriodicTimer` loop gives you cancellation
on shutdown, DI scoping per iteration, structured logging, and no reentrancy — the timer
becomes an implementation detail rather than the architecture.

## Common Mistakes

- **An `async` lambda as a `TimerCallback`.** Silent `async void`.
- **Assuming callbacks are serialised.** `System.Threading.Timer` overlaps them freely.
- **Not keeping a reference to the `Timer`.** With no root, the GC collects it and the
  callbacks silently stop — a classic "my job ran for an hour and then didn't" bug.
- **`Dispose()` and assuming callbacks have stopped.** Use the `WaitHandle` overload.
- **Counting ticks to measure elapsed time.** Ticks are dropped and delayed; use a clock.
