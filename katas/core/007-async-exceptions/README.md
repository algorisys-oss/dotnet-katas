---
id: core/007-async-exceptions
title: "Why does this async method's exception silently crash the process — and how would await have caught it?"
topic: core
subtopic: async
difficulty: senior
companies: []
tags: [async, exceptions, task, aggregateexception]
estimated_minutes: 25
---

## Problem

Three behaviours to explain:

```csharp
// 1. Why does this throw InvalidOperationException, not AggregateException?
try { await SomethingFaulted(); } catch (Exception ex) { /* what type is ex? */ }

// 2. Why does this throw the *first* exception only, even when both tasks fail?
try { await Task.WhenAll(failingA, failingB); } catch (Exception ex) { /* both? */ }

// 3. Why does this crash the process?
async void OnButtonClick(...) { await SomeNetworkCall(); }
```

Walk through how exceptions cross `await` boundaries, where they get parked when no one awaits, and what `Task.Exception` actually contains versus what `await` re-throws.

## Clarifying Questions

- Is it `async Task`, `async Task<T>`, or `async void`? They have radically different exception flows.
- Is the caller `await`ing or fire-and-forgetting?
- Do we need access to *all* failures from a `WhenAll` group or just one?
- What's the .NET version? Pre-4.5 had `TaskScheduler.UnobservedTaskException` semantics that have changed.

## Solution

```csharp
public static async Task ThrowAfterDelay(int ms)
{
    await Task.Delay(ms);
    throw new InvalidOperationException("boom");
}

// Surfaces the first failure as InvalidOperationException, not AggregateException.
public static async Task<string> WhenAllSurfacesFirstViaAwait()
{
    var t1 = ThrowAfterDelay(1);
    var t2 = ThrowAfterDelay(1);
    try { await Task.WhenAll(t1, t2); return "no-throw"; }
    catch (InvalidOperationException ex) { return $"single:{ex.Message}"; }
}

// To see ALL failures, read Task.Exception after the await rethrows.
public static async Task<int> WhenAllAggregatedCount()
{
    var t1 = ThrowAfterDelay(1);
    var t2 = ThrowAfterDelay(1);
    var both = Task.WhenAll(t1, t2);
    try { await both; } catch { /* swallow */ }
    return both.Exception!.InnerExceptions.Count;   // 2
}
```

## Walkthrough

A `Task` that faults stores its exception as an `AggregateException` in `Task.Exception`. The `Task` is now in `Faulted` state. Two access paths exist, and they behave differently:

```text
┌────────────────────┐
│ Task.IsFaulted     │
│ Task.Exception ────┼──→ AggregateException { InnerExceptions: [...] }
└────────────────────┘
        ▲
        │  reads aggregated bag, never throws
        │
   ┌────┴─────┐
   │  await t │──→ rethrows ONE inner exception (the first), unwrapped
   └──────────┘
```

So `await` is sugar that *unwraps and rethrows* `Task.Exception.InnerExceptions[0]` — the original exception type, with its original stack trace, plus a synthetic `--- End of stack trace from previous location ---` boundary.

That answers (1): `await` always rethrows the first inner exception in its original type, not the wrapper. The `AggregateException` is preserved on `Task.Exception` for callers who want it.

For (2) — `Task.WhenAll(t1, t2)` returns a single `Task` whose `Exception.InnerExceptions` contains *all* failures from the input tasks. But `await` still unwraps and throws only the first. To inspect all of them, read `task.Exception` directly after catching.

```csharp
try { await Task.WhenAll(t1, t2); }
catch
{
    foreach (var inner in Task.WhenAll(t1, t2).Exception!.InnerExceptions)
        log.Error(inner, "WhenAll failure");
}
```

Better idiom — capture the combined Task once, then either `await` or inspect:

```csharp
var both = Task.WhenAll(t1, t2);
try { await both; }
catch
{
    foreach (var inner in both.Exception!.InnerExceptions) log.Error(inner, "...");
}
```

For (3) — `async void` is the dangerous one. It has no `Task` to park exceptions on. The compiler-generated state machine for `async void` calls into `AsyncVoidMethodBuilder.SetException`, which posts the exception to the *captured `SynchronizationContext`* at the time the method was called — typically the UI dispatcher in WinForms/WPF, or the request-thread sync context in legacy ASP.NET. If there's no sync context (console apps, thread-pool threads, ASP.NET Core), the exception **crashes the process**.

```text
async void OnClick(...)         async Task OnClick(...)
{                              {
    throw;                          throw;
}                              }
↓                              ↓
AsyncVoidMethodBuilder         AsyncTaskMethodBuilder
    .SetException(ex):              .SetException(ex):
        sync.Post(_ =>                  task.TrySetException(ex);
            ExceptionDispatch                          ↑
            .Throw(ex));                          stored, not thrown
       ↑
   thread crash if no
   sync context
```

So the rule: **return `Task` from every async method except event handlers.** Event handlers (Button_Click, etc.) must be `async void` because the framework's delegate signature is `void`. Wrap their bodies in `try/catch` that goes nowhere except a logger.

```csharp
async void Button_Click(object s, EventArgs e)
{
    try { await DoWorkAsync(); }
    catch (Exception ex) { _log.Error(ex, "click handler"); }
}
```

**Fire-and-forget** has a softer version of the same problem. `_ = SomeAsync();` discards the Task, but the Task still exists — it just has no observer. If it faults, since .NET 4.5 the default behaviour is that the exception is *swallowed* (logged via `TaskScheduler.UnobservedTaskException` event). Pre-4.5 it would crash on next GC. In either case: don't fire-and-forget without a `try/catch` inside the async lambda or a continuation that observes the Task.

## Tradeoffs

- **`await` for the simple path; `Task.Exception` for the diagnostic path.** Most code wants `await`'s single-exception unwrap. Logging code, dashboards, and retry policies want all of them.
- **`async void` for event handlers only.** Anywhere else it's a bug — exceptions become unrecoverable, the method can't be `await`ed, and it can't return a result.
- **`ConfigureAwait(false)` doesn't change exception semantics**, only the resumption context. See `core/004-configureawait-false`.
- **Aggregating failures with `WhenAll`** is the right pattern when you want to fail-fast-but-report-all (e.g., parallel HTTP calls). For "first-fail-cancels-rest", combine with `CancellationToken` and pass it into each call.

## Alternatives

1. **`Task.WhenAny`** — completes when the first task does, succeeded or failed. Does *not* observe the others; you must `await` them too or you risk unobserved exceptions.
2. **`AggregateException.Flatten()`** — recursively unwraps nested `AggregateException`s (created when a `WhenAll` task itself contains a `WhenAll` result). Important for deeply nested parallel pipelines.
3. **`Task.ContinueWith(t => log(t.Exception), TaskContinuationOptions.OnlyOnFaulted)`** — pre-async/await pattern. Still works; less readable than `try { await } catch {}`.
4. **`AsyncContext` from Stephen Cleary's `Nito.AsyncEx`** — single-threaded sync context for console apps that need `async void` semantics safely.

## Follow-up Questions

- Why does `await` rethrow with an unmangled stack trace, where pre-async/await `Task.Wait()` produced wrapped `AggregateException` stacks?
- What does `Task.GetAwaiter().GetResult()` do differently from `Task.Wait()` in terms of exception flow?
- An `IDisposable` is captured inside an `async void`. The method throws. Does `Dispose` run?
- Why is `async Task Main()` safe but `async void Main()` is not?
- What is `TaskScheduler.UnobservedTaskException` and when does it fire?

## Common Mistakes

- Catching `AggregateException` from `await Task.WhenAll(...)`. `await` already unwrapped — your catch never matches.
- Using `async void` outside event handlers because "I don't need a return value". Exceptions become process-crashers.
- `Task.Run(async () => { await ... })` with no `await` on the outer Task. The exception is parked on a Task no one observes.
- Calling `.Result` or `.Wait()` from a UI/ASP.NET Framework thread: deadlock, plus exceptions wrap into `AggregateException`.
- Logging the wrong exception in `Task.WhenAll` failures: catching the unwrapped first one but missing the rest.
