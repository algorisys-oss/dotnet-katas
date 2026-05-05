---
id: core/009-delegates-multicast
title: "When you += three Func<int,int> handlers and invoke once, what value do you get back?"
topic: core
subtopic: language
difficulty: mid
companies: []
tags: [delegate, multicast, event, invocation-list]
estimated_minutes: 15
---

## Problem

```csharp
Func<int, int> chain = x => x + 1;
chain += x => x * 10;
chain += x => x - 7;

var result = chain(5);   // ?
```

Then a follow-up: in this event-style code, what happens to subscribers after the throw?

```csharp
Action<int>? onValue = null;
onValue += x => log.Info("a", x);
onValue += _ => throw new InvalidOperationException();
onValue += x => log.Info("c", x);

onValue?.Invoke(7);   // does "c" run?
```

Walk through what `+=` builds, what `Invoke` does at the IL level, and how to fix the partial-invocation problem.

## Clarifying Questions

- Are these multicast `Action`s (no return) or `Func`s (return)? Different correctness implications.
- Is the publisher trusted (your code) or untrusted (third-party plugins)?
- Do all subscribers need to run regardless of failures, or is fail-fast acceptable?
- Are subscribers added/removed concurrently?

## Solution

```csharp
// 1. Multicast Func: invocation returns only the LAST handler's result.
var result = chain(5);   // -2  (the third lambda, applied to 5)

// 2. To see every intermediate result, walk the invocation list manually.
var all = chain.GetInvocationList()
    .Cast<Func<int,int>>()
    .Select(d => d(5))
    .ToList();   // [6, 50, -2]

// 3. To survive throwing subscribers, walk the list and try/catch each.
public static int RaiseAll(Action<int>? handler, int value)
{
    if (handler is null) return 0;
    var errs = new List<Exception>();
    int n = 0;
    foreach (Action<int> h in handler.GetInvocationList())
    {
        try { h(value); n++; }
        catch (Exception ex) { errs.Add(ex); }
    }
    if (errs.Count > 0) throw new AggregateException(errs);
    return n;
}
```

## Walkthrough

`+=` on a delegate calls `Delegate.Combine`, which returns a *new* multicast delegate — the original is not mutated. The result has an internal invocation list of length N when N handlers have been combined.

```text
chain = a               → invocation list: [a]
chain += b              → invocation list: [a, b]   (new delegate)
chain += c              → invocation list: [a, b, c]
```

Calling `chain(5)` is implemented (per the BCL) as a loop over the invocation list:

```csharp
// pseudo-implementation of MulticastDelegate.DynamicInvokeImpl
TResult? result = default;
foreach (var d in invocationList) result = d.SingleInvoke(args);
return result;
```

The loop overwrites `result` on every iteration. So for a `Func<T,TR>` chain, the value returned by `chain(arg)` is the result of the **last** handler in the list. Every prior result is computed and discarded. For an `Action<T>` chain it's irrelevant — there's no return.

This is why nearly all real-world delegate chains use `Action`/event semantics, not `Func`. A multicast `Func` is almost always a design smell — if you want all the answers, walk `GetInvocationList()` manually.

**Subscriber failures.** The same loop has no `try/catch`. If the second handler throws, the loop exits with that exception. The third handler is never invoked. For event-style code this is dangerous: a buggy plugin can prevent all subsequent subscribers (logging, metrics, cleanup) from running.

The fix is to walk the invocation list yourself and decide the failure policy per call site:

```csharp
foreach (Action<int> h in handler.GetInvocationList())
{
    try { h(value); }
    catch (Exception ex) { _log.Warning(ex, "subscriber failed"); }
}
```

**Operator details:**

- `+=` is `Combine`. The new delegate has length `Length + 1`.
- `-=` is `Remove`. It removes the *last* occurrence of the matching handler. If `a` was added twice and you `-= a` once, one copy remains.
- Equality: two delegates are equal if their target instance and method are the same. `chain -= someLambda` doesn't work cleanly if `someLambda` was created inline (you'd need a stored reference).
- A null delegate is legal; calling `null()` throws `NullReferenceException`. Use `chain?.Invoke(arg)`.

**Thread safety.** `+=` and `-=` are read-modify-write on the field. Concurrent subscribe/unsubscribe needs `Interlocked.CompareExchange` or `lock`:

```csharp
private static EventHandler? _handler;
public static void Subscribe(EventHandler h)
{
    EventHandler? before, after;
    do
    {
        before = _handler;
        after = (EventHandler?)Delegate.Combine(before, h);
    } while (Interlocked.CompareExchange(ref _handler, after, before) != before);
}
```

The C# `event` keyword generates this lock-free pattern automatically when you write `public event EventHandler Foo;` and don't override `add/remove`.

## Tradeoffs

- **Multicast is implicit in the type system.** Every `Action<T>` is a potential multicast delegate. Most callers don't realise.
- **Direct `Invoke` is fast** — single virtual call per handler, ~ns level. `GetInvocationList` allocates a `Delegate[]`, so prefer it only when you need the per-handler control.
- **`event` keyword vs raw delegate field.** `event` exposes only `+=` / `-=` to outside callers; the field itself is private. Raw delegate fields can be reassigned (`chain = null`) by anyone with access — usually a bug.
- **`Func` chains are almost never what you want.** Use a single `Func` or an `IEnumerable<Func>` collected explicitly.

## Alternatives

1. **`event` keyword** — same multicast semantics, better encapsulation. Default for "many subscribers, one publisher" patterns.
2. **`IObservable<T>` (Reactive Extensions)** — push-based, with explicit error/complete signals. Subscribers register via `Subscribe`, get an `IDisposable` to unsubscribe.
3. **`IEnumerable<Func<T, TR>>` collected explicitly** — when you actually want all return values. No multicast magic; it's just a list.
4. **Mediator/event bus pattern** — when subscribers don't know about the publisher type. Adds indirection, useful for cross-cutting concerns.

## Follow-up Questions

- Why does `event EventHandler MyEvent` produce a private field plus thread-safe `add/remove` methods?
- Compile a `Func<int,int>` lambda. Where does the closure object end up — heap or stack?
- What's the difference between `Delegate.Combine` and `Delegate.CombineImpl`? Why do delegates inherit from `MulticastDelegate`, not `Delegate`?
- How does `?.Invoke()` differ from `?.()` in terms of IL? (Trick: they're identical.)
- If you `+=` the same handler twice, does `-=` remove both?

## Common Mistakes

- Reading `chain(arg)` as "call all handlers and aggregate" — for `Func`, only the last result survives.
- Subscribing inline (`chain += x => DoIt(x)`) and then trying to `-=` the same lambda by writing it out again — different delegates, no removal.
- Forgetting to null-check before invoking — race-condition NRE if the last subscriber unsubscribes between the check and the call. Use `chain?.Invoke(arg)`.
- Letting a buggy subscriber crash the publisher. Catch per-handler when you can't trust the list.
- Holding a long-lived publisher with short-lived subscribers — classic memory leak. Subscribers can't be GC'd while the publisher delegate references them.
