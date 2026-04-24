---
id: core/003-async-await-state-machine
title: "What does the compiler actually generate when you write `await`?"
topic: core
subtopic: async
difficulty: senior
companies: [Microsoft, Razorpay, Amazon]
tags: [async, await, state-machine, task, compiler]
estimated_minutes: 35
---

## Problem

The interviewer says: "Take this method and walk me through exactly what the compiler generates, on the heap and the stack, step by step."

```csharp
public async Task<int> FetchAndParseAsync(HttpClient http, string url)
{
    var body = await http.GetStringAsync(url);
    return int.Parse(body);
}
```

Follow-ups the interviewer will absolutely ask:

1. How many allocations happen in the happy path? In the synchronous-completion path?
2. If `GetStringAsync` throws, where does the exception surface, and who captures it?
3. What does `async Task` return before any `await` executes? What does `async ValueTask` return?
4. Why is `async void` dangerous and `async Task` not?

## Clarifying Questions

- Target TFM? (Pre-.NET 5 state machine is heap-allocated unconditionally; .NET 5+ uses `IAsyncStateMachine` as a struct and promotes to heap only on real suspension.)
- Is `ConfigureAwait(false)` expected or omitted? (Changes which `TaskAwaiter` is picked and whether the sync context is captured.)
- Are optimisations on? (Tier 1 JIT can inline simple continuations.)

## Solution

The compiler rewrites the method into three pieces:

1. A **struct** implementing `IAsyncStateMachine` that stores every local, parameter, and a `_state` field.
2. A **stub method** named `FetchAndParseAsync` that creates the state machine struct, wires up an `AsyncTaskMethodBuilder<int>`, and calls `builder.Start(ref sm)`.
3. A `MoveNext` method on the struct that is the actual body, with labels for each suspension point.

Approximate lowered code:

```csharp
[StructLayout(LayoutKind.Auto)]
private struct FetchAndParseAsync_SM : IAsyncStateMachine
{
    public int <>1__state;
    public AsyncTaskMethodBuilder<int> <>t__builder;

    // Hoisted locals + parameters:
    public HttpClient http;
    public string url;
    public TaskAwaiter<string> <>u__1;     // saved awaiter at suspension
    private string <body>5__2;             // hoisted local 'body'

    void IAsyncStateMachine.MoveNext()
    {
        int num = <>1__state;
        int result;
        try
        {
            TaskAwaiter<string> awaiter;
            if (num != 0)
            {
                awaiter = http.GetStringAsync(url).GetAwaiter();
                if (!awaiter.IsCompleted)
                {
                    <>1__state = num = 0;
                    <>u__1 = awaiter;
                    <>t__builder.AwaitUnsafeOnCompleted(ref awaiter, ref this);
                    return;                          // ⬅ SUSPENSION
                }
            }
            else
            {
                awaiter = <>u__1;
                <>u__1 = default;
                <>1__state = num = -1;
            }

            <body>5__2 = awaiter.GetResult();        // pulls value or rethrows
            result = int.Parse(<body>5__2);
        }
        catch (Exception ex)
        {
            <>1__state = -2;
            <body>5__2 = null;
            <>t__builder.SetException(ex);           // ⬅ pushes exception onto the Task
            return;
        }

        <>1__state = -2;
        <body>5__2 = null;
        <>t__builder.SetResult(result);              // ⬅ completes the Task with value
    }

    void IAsyncStateMachine.SetStateMachine(IAsyncStateMachine sm) => <>t__builder.SetStateMachine(sm);
}

public Task<int> FetchAndParseAsync(HttpClient http, string url)
{
    var sm = new FetchAndParseAsync_SM
    {
        http = http,
        url = url,
        <>t__builder = AsyncTaskMethodBuilder<int>.Create(),
        <>1__state = -1,
    };
    sm.<>t__builder.Start(ref sm);   // calls MoveNext once synchronously
    return sm.<>t__builder.Task;
}
```

The state machine is a **struct**. It's laid out on the stack and passed by `ref` everywhere. Only if the first `await` doesn't complete synchronously does the runtime *box* the struct into a heap object (inside `AwaitUnsafeOnCompleted` or `SetStateMachine`) so the continuation can outlive the stack frame.

## Walkthrough

Three state transitions matter:

**State -1 (initial).** The stub calls `Start`, which calls `MoveNext` once. Execution runs synchronously until it hits the first `await`.

**At the await.** The awaiter is fetched via `GetAwaiter()`. If `IsCompleted` is true (the `Task` already finished — e.g., cached DNS + HTTP/2 connection reuse + small response that came back before the JIT returned), there is **no suspension**. `GetResult()` is called directly, the method continues, and the state machine never leaves the stack. This is the fast path; the only allocation is the returned `Task<int>`.

If `IsCompleted` is false, the state machine is boxed, `_state` is set to 0 (the "resume at label 0" marker), and `AwaitUnsafeOnCompleted` registers a continuation on the awaiter. `MoveNext` returns. The caller of `FetchAndParseAsync` gets back a `Task<int>` that has not yet completed.

**State 0 (resumed).** When the underlying IO finishes, the scheduler invokes the continuation, which calls `MoveNext` again. `num` is 0 → we jump to the post-await path, `GetResult()` pulls the string, `int.Parse` runs, `SetResult` completes the `Task<int>`.

**Exception handling.** The entire body is in a single try/catch. Any exception (from the awaiter, from `int.Parse`, from user code) routes to `builder.SetException(ex)`, which transitions the returned `Task` to the `Faulted` state. The exception is re-thrown when someone `await`s that task.

```text
ALLOCATIONS in the happy async path (first await suspends):

 1. Task<int>     from AsyncTaskMethodBuilder<int>.Task getter — returned to caller
 2. Box of state  machine struct (once, on first suspension)
 3. Action         continuation delegate (pooled since .NET Core 2.1 in common shapes)

In the sync-completes-fast path:
 1. Task<int>     still returned, but cached Task<TResult>.FromResult is used for
                  bool / small ints / most common values (more on ValueTask<T> below).

ValueTask<int> changes the picture: if sync-completes, it returns by value,
zero heap allocations. If suspends, it wraps a Task<int> and matches async allocation.
Use ValueTask only when you measure a hot path AND the API is single-await.
```

**`async void`.** The generated stub uses `AsyncVoidMethodBuilder`. Exceptions go to `SynchronizationContext.Current.Post(...)` instead of a Task. In ASP.NET Core there is no sync context, so `async void` exceptions tear the process down. Never use `async void` outside event handlers.

## Tradeoffs

- **Task vs ValueTask.** `ValueTask<T>` wins when the operation frequently completes synchronously (cache hit, buffered read). Cost: must be awaited at most once and must not be stored. If either rule is broken, behaviour is undefined.
- **`ConfigureAwait(false)` on library code.** Skips the `SynchronizationContext` / `TaskScheduler` capture on the awaiter. Saves a capture + post, and avoids UI-thread deadlocks in legacy WPF / WinForms callers. Irrelevant in ASP.NET Core (no sync context), but harmless.
- **Capturing vs hoisting.** Every local referenced after an `await` is promoted to a field on the state machine struct — it lives as long as the task. If that local is a `byte[1_000_000]`, you're keeping a megabyte alive until the task completes. Shorten scopes.
- **`IAsyncEnumerable<T>` vs a `Task<IEnumerable<T>>`.** If results stream, the former suspends per-element instead of per-method and lets the consumer backpressure the producer. Costs a slightly different state-machine shape (`AsyncIteratorMethodBuilder`).

## Alternatives

1. **Return `Task` directly without `async`:**
   ```csharp
   public Task<int> FetchAndParseAsync(HttpClient http, string url) =>
       http.GetStringAsync(url).ContinueWith(t => int.Parse(t.Result));
   ```
   Avoids the state machine *if* the entire body is a single chain. But `ContinueWith` captures `TaskScheduler.Current` (not `Default`), is awkward to compose, and doesn't propagate cancellation nicely. Rarely the right move since C# 7.1 brought `return http.GetStringAsync(url).ContinueWith(...)` alternatives.
2. **Delegate to a synchronous wrapper via `.Result`:** deadlocks under a sync context, wastes a thread. Interviewer asks this to see if you'll recognise and refuse.
3. **Start the task without `await`:**
   ```csharp
   public Task<int> FetchAndParseAsync(HttpClient http, string url) =>
       Parse(http.GetStringAsync(url));
   async Task<int> Parse(Task<string> pending) => int.Parse(await pending);
   ```
   Moves the state machine to a smaller helper so the outer method stays fast.

## Follow-up Questions

- Where is the continuation delegate scheduled to run — on the thread pool, the current sync context, or the captured scheduler?
- If the state machine is a struct, how does it survive across `await`? Walk through the boxing call chain.
- What happens if `int.Parse` throws? Who sees the exception, and at what point in which thread?
- Why does `await Task.Yield()` yield even though the task it produces is never `IsCompleted`?
- `async Task<T>` vs `async IAsyncEnumerable<T>`: when does each suspend, and where does backpressure live?

## Common Mistakes

- Assuming "await is non-blocking" means "non-allocating". Every non-sync-complete await suspends state-machine-sized memory to the heap.
- `async void` in library code — the state machine rethrows on a thread you don't own.
- `.Result` on a `Task<T>` inside an `async` method because "it's already done". Blocks the current thread and can deadlock if the task's continuation wants back onto that same thread.
- Using `Task.Run(() => await ...)` in ASP.NET Core because "async is slow". Allocates a second state machine and steals a thread pool thread for no reason.
- Forgetting that `await` in a `catch` block creates a second state transition point — with its own hoisted locals.
