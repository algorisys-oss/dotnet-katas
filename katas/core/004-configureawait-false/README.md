---
id: core/004-configureawait-false
title: "Why does this WinForms app deadlock when the library inside calls .Result?"
topic: core
subtopic: async
difficulty: senior
companies: [Microsoft, Razorpay]
tags: [async, configureawait, sync-context, deadlock]
estimated_minutes: 30
---

## Problem

A Windows desktop team integrates your library and reports: clicking a button hangs the app forever. The offending path:

```csharp
// The library you ship:
public static class HttpLib
{
    public static async Task<string> GetAsync(HttpClient c, string url)
    {
        var s = await c.GetStringAsync(url);
        return s.Trim();
    }
}

// Their click handler:
private void Button_Click(object sender, EventArgs e)
{
    var text = HttpLib.GetAsync(_client, "https://example.org").Result;   // hangs
    _label.Text = text;
}
```

1. Explain exactly why this hangs. Draw the cycle.
2. Where should `ConfigureAwait(false)` go and why?
3. After the fix, the same code in ASP.NET Core works fine without `ConfigureAwait(false)`. Why?
4. Is `ConfigureAwait(false)` all-or-nothing? What happens if you add it only on some `await`s?

## Clarifying Questions

- Which sync context is active in WinForms / WPF / classic ASP.NET / ASP.NET Core? (WinForms/WPF: yes, single UI thread. Classic ASP.NET: yes, per-request. ASP.NET Core: none.)
- Is the library shipped on .NET Framework, .NET Core 3.x, or .NET 6+? (Same deadlock, different mitigation options by TFM.)
- Can we delete the `.Result` call from the caller? (Yes if we control it; no if it's a user handler we don't own.)

## Solution

Inside the library, add `ConfigureAwait(false)` to every `await`:

```csharp
public static async Task<string> GetAsync(HttpClient c, string url)
{
    var s = await c.GetStringAsync(url).ConfigureAwait(false);
    return s.Trim();
}
```

That fixes the deadlock for any caller. The real fix on the caller side, if you own it, is to not block on async with `.Result`:

```csharp
private async void Button_Click(object sender, EventArgs e)  // async void is OK only for event handlers
{
    var text = await HttpLib.GetAsync(_client, "https://example.org");
    _label.Text = text;
}
```

## Walkthrough

The deadlock needs three ingredients: a single-threaded sync context, a blocking wait on the UI thread, and an `await` that tries to resume *on* the UI thread.

```text
                  UI thread (WinForms sync context)
                  ┌────────────────────────────────────┐
                  │ Button_Click runs                  │
                  │                                    │
                  │  HttpLib.GetAsync(...)             │
                  │    ├── compiles to state machine   │
                  │    ├── await GetStringAsync()      │
                  │    │      captures SyncCtx         │
                  │    │      suspension scheduled:    │
                  │    │        "resume on UI thread"  │
                  │    └── returns a Task              │
                  │                                    │
                  │  .Result  ⬅ BLOCKS THIS THREAD     │
                  └────────────────────────────────────┘

             HTTP response arrives on a threadpool thread
             The continuation posts: "UI thread, please run MoveNext"
                                    ⬅ UI thread is blocked in .Result
                                    ⬅ will NEVER dequeue the post
                                    ⬅ await will NEVER complete
                                    ⬅ .Result will NEVER return
                                       → DEADLOCK
```

When you `await` something and don't disable context capture, the generated state machine calls `GetAwaiter().AwaitUnsafeOnCompleted(ref awaiter, ref sm)`. The default awaiter stores `SynchronizationContext.Current` (or `TaskScheduler.Current` if there isn't one) and, on completion, does `ctx.Post(MoveNext)` — which enqueues the continuation onto the UI message loop.

`.Result` on the UI thread blocks the UI message loop. The loop never runs again, so the posted continuation never fires, the task never completes, and `.Result` never unblocks. Classic reentrancy deadlock.

`ConfigureAwait(false)` returns a different awaiter whose `OnCompleted` posts to `ThreadPool.UnsafeQueueUserWorkItem` instead of the captured context. The continuation runs on a thread-pool thread, the task completes, `.Result` returns. No UI-thread message loop required.

**ASP.NET Core has no `SynchronizationContext`.** Its request pipeline runs on the thread pool. So `await` captures `null`, and resumes on any available thread-pool thread by default. There's nothing to deadlock on. That's why `ConfigureAwait(false)` is a no-op there — but not wrong to add.

**Library vs application rule.** Library code does not know what context its callers run in. Always `ConfigureAwait(false)` in libraries. Application code that knows it's on a UI thread *and* needs to write to UI from within an async method should *not* configure away, because it wants to resume on the UI thread.

**Is it all-or-nothing?** Only the first `await` after the last context capture matters — once you go off-context, subsequent awaits don't recapture unless you explicitly post. But you should add it *everywhere* in the library, because someone refactoring might rearrange awaits and lose the first-one-wins guarantee. Mechanical consistency > clever minimalism.

## Tradeoffs

- **Cost of `ConfigureAwait(false)`** is negligible — you allocate a `ConfiguredTaskAwaitable` struct that's consumed immediately. No measurable perf impact.
- **Readability tax.** Every `await foo().ConfigureAwait(false)` is noisier. Some teams use a Roslyn analyzer (CA2007) to enforce it; others prefer the `Task<T>.CAF()` alias helper. Neither is standard.
- **App code with UI access**. Opting out of context resume in app code means you must `Dispatcher.InvokeAsync(...)` or `BeginInvoke(...)` to touch UI state after the await. More code, more chances to get it wrong. Leave the library opted out, the app opted in.
- **Global "no sync context" switch** (.NET 6's `Task.ConfigureAwait` defaulting, not standard) — don't. Explicit is better.

## Alternatives

1. **Force an async-all-the-way caller.** If you own the call site, `.Result` and `.Wait()` must go. `async void` for event handlers in UI, `await` everywhere else.
2. **`TaskScheduler.Default` for an inner island.** `await Task.Run(() => lib.GetAsync(...))` gets the first continuation onto the thread pool even without `ConfigureAwait(false)`. Works, but wastes a thread-pool thread to work around a library bug that should have been fixed at the source.
3. **`ValueTask`** doesn't change the sync-context story; it still defaults to capturing. Don't reach for `ValueTask` as a deadlock fix.
4. **`TaskAsyncEnumerableExtensions.ConfigureAwait(false)`** for `await foreach` and `await using`. Same mechanism, same discipline applies to `IAsyncEnumerable<T>` and `IAsyncDisposable`.

## Follow-up Questions

- Explain why ASP.NET Core dropped the per-request `SynchronizationContext` that classic ASP.NET had. What broke? What got faster?
- If the library ships `Task<string> GetAsync(...)` (no `async` keyword, returns a composed `Task`), is `ConfigureAwait(false)` still relevant? Why/why not?
- `await using` a disposable: where does `ConfigureAwait(false)` go?
- Show a case where `ConfigureAwait(false)` in the library is *not* enough because the caller itself introduces another capture.
- `.GetAwaiter().GetResult()` vs `.Result` — is the difference observable for a faulted task? For a cancelled task?

## Common Mistakes

- "ConfigureAwait(false) makes async faster." No — it only changes where the continuation resumes.
- Adding `ConfigureAwait(false)` *only* to the outermost await. If an inner await recaptures and the caller blocks, still deadlocks.
- Using `.Result` inside a library "for convenience" because "the task is already done". It rarely is; when it isn't, you've created a hazard.
- Assuming `Task.Run(() => doStuff())` from a UI thread rescues a blocked wait. It doesn't if the inner code itself posts back to the UI thread.
- Believing ASP.NET Core's lack of sync context means `ConfigureAwait(false)` is wrong there. It's a no-op but harmless — libraries should still include it for cross-platform use.
