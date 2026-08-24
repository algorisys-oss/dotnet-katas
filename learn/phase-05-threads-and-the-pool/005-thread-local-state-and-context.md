---
id: "phase-05/005-thread-local-state-and-context"
title: "Ambient State: ThreadLocal, AsyncLocal, and Why One of Them Breaks"
phase: 5
sequence: 5
difficulty: "advanced"
tags: ["threads", "asynclocal", "threadlocal", "execution-context"]
prerequisites: ["phase-05/004-cpu-bound-vs-io-bound"]
estimated_minutes: 13
---

## Concept

Sometimes a value should be ambient — available deep in a call stack without threading it
through every signature. Correlation IDs, the current user, a transaction scope, a culture.

.NET gives you two mechanisms that look interchangeable and are not:

- **`ThreadLocal<T>`** / `[ThreadStatic]` — one slot per **thread**. A value set on thread 7
  is visible only on thread 7.
- **`AsyncLocal<T>`** — one slot per **logical async flow**. It rides on `ExecutionContext`,
  which is captured at every `await` and restored when the continuation runs, on whatever
  thread that turns out to be.

Since an async method routinely resumes on a *different* thread than it started on,
`ThreadLocal` is simply wrong for anything that crosses an `await`. That is the entire
distinction, and it explains a whole family of "my correlation ID is null but only sometimes"
bugs.

## Key Insight

> `await` may change your thread but never your `ExecutionContext`. Ambient state that must
> survive an `await` belongs in `AsyncLocal<T>`, never in `ThreadLocal<T>`.

## Experiment

```csharp
var threadLocal = new ThreadLocal<string>();
var asyncLocal  = new AsyncLocal<string>();

static void Show(string label, ThreadLocal<string> tl, AsyncLocal<string> al) =>
    Console.WriteLine($"{label,-22} thread={Environment.CurrentManagedThreadId,3}  " +
                      $"ThreadLocal={tl.Value ?? "<null>",-8} AsyncLocal={al.Value ?? "<null>"}");

threadLocal.Value = "req-42";
asyncLocal.Value  = "req-42";
Show("before await", threadLocal, asyncLocal);

await Task.Delay(50);
Show("after await", threadLocal, asyncLocal);

await Task.Run(() => Show("inside Task.Run", threadLocal, asyncLocal));

// AsyncLocal flows DOWN into child work, but changes there do not flow back UP.
await Task.Run(() =>
{
    asyncLocal.Value = "changed-in-child";
    Show("child after set", threadLocal, asyncLocal);
});
Show("parent after child", threadLocal, asyncLocal);
```

## Expected Output

```
before await           thread=  1  ThreadLocal=req-42   AsyncLocal=req-42
after await            thread=  5  ThreadLocal=<null>   AsyncLocal=req-42
inside Task.Run        thread=  7  ThreadLocal=<null>   AsyncLocal=req-42
child after set        thread=  7  ThreadLocal=<null>   AsyncLocal=changed-in-child
parent after child     thread=  7  ThreadLocal=<null>   AsyncLocal=req-42
```

The thread changed at the `await` and `ThreadLocal` went null — silently. `AsyncLocal`
followed the logical flow. And the last two lines show the copy-on-write behaviour: the child
saw the parent's value and could change its own copy, but the parent was unaffected.

## Challenge

1. Change `asyncLocal` to hold a mutable class and set a *property* on it in the child. Does
   the parent see the change? Explain why this differs from assigning `.Value`.
2. Call `ExecutionContext.SuppressFlow()` before a `Task.Run` and observe what `AsyncLocal`
   reports inside. When is suppressing flow the right thing to do?
3. Set an `AsyncLocal` inside a `foreach` that starts 1,000 tasks. Measure allocations. Each
   *write* copies the context — where does that cost land?

## Deep Dive

`AsyncLocal<T>` is the machinery underneath things you already use. `ILogger` scopes,
`Activity.Current` (and therefore distributed tracing), `TransactionScope`, and
`HttpContextAccessor` in ASP.NET Core are all `AsyncLocal` at the bottom. Knowing that
explains why `IHttpContextAccessor.HttpContext` is null in a fire-and-forget task started
without awaiting: nothing captured the context for it, or the request completed and the
context was cleared.

The performance shape is important: **reads are cheap, writes are not**. `ExecutionContext`
is immutable, so setting `.Value` allocates a new context and every subsequent `await`
captures the larger one. Setting an `AsyncLocal` once per request is fine. Setting one in a
loop is a real allocation source.

`[ThreadStatic]` still has legitimate uses — a per-thread scratch buffer or random-number
generator in genuinely thread-bound, synchronous code (`Random.Shared` is implemented this
way). The rule is simply that it must not span an `await`.

## Common Mistakes

- **`[ThreadStatic]` or `ThreadLocal` for request-scoped data in an async app.** Works in
  testing when everything completes synchronously; goes null under load.
- **Expecting a child's `AsyncLocal` write to be visible to the parent.** Flow is downward
  only.
- **Setting `AsyncLocal` inside a hot loop.** Each write copies the execution context.
- **Fire-and-forget without capturing context.** `_ = DoWorkAsync()` from a request will
  often find the ambient state already gone.
