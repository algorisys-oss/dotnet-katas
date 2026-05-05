---
id: core/021-task-vs-valuetask
title: "When does ValueTask<T> beat Task<T> — and what are its sharp edges?"
topic: core
subtopic: async
difficulty: mid
companies: []
tags: [task, valuetask, async, allocation, performance]
estimated_minutes: 15
---

## Problem

Common Junior/Mid interview question:

> "Explain the difference between `Task<T>` and `ValueTask<T>`."

Build a `CachedFetcher` with two methods:

- `Task<int> GetWithTaskAsync()` — the obvious code, allocates a `Task` even on cache hits.
- `ValueTask<int> GetWithValueTaskAsync()` — returns synchronously without allocation when the result is cached.

Then explain the **two rules** you must not violate when using `ValueTask`.

## Clarifying Questions

- Is the path *frequently synchronous*? That's the main win of `ValueTask`. Otherwise stay with `Task`.
- Do callers `await` the result, or store it for later? `ValueTask` is one-shot.
- Is this a public API? Stick with `Task` unless you can document the constraints.
- Are we allocating in a hot path? Measure first; the gain is usually small.

## Solution

```csharp
public class CachedFetcher
{
    private int? _cached;

    public ValueTask<int> GetWithValueTaskAsync()
    {
        if (_cached is { } v) return new ValueTask<int>(v);   // sync — zero alloc
        return SlowPathAsync();
    }

    private async ValueTask<int> SlowPathAsync()
    {
        await Task.Delay(1);
        _cached = 42;
        return _cached.Value;
    }
}
```

## Walkthrough

### Why `Task<T>` allocates on every async return

```csharp
public async Task<int> GetWithTaskAsync()
{
    if (_cached is { } v) return v;     // even this allocates a Task!
    await Task.Delay(1);
    return 42;
}
```

`async Task<int>` always returns a `Task<int>` object, even when the body completes synchronously. The compiler-generated state machine wraps the result in a `Task<int>` for the await machinery. The runtime caches `Task.FromResult(0)`, `Task.FromResult(true)`, `Task.FromResult(false)`, but for arbitrary `int` values it allocates a fresh `Task<int>` every call.

For methods called millions of times where the synchronous path is common (cache, fast accessors), that's millions of garbage Tasks per second.

### Why `ValueTask<T>` doesn't allocate on the sync path

`ValueTask<T>` is a struct that's *either*:
- A direct `T` value (synchronous completion), or
- A reference to a `Task<T>` / `IValueTaskSource<T>` (asynchronous completion).

```text
ValueTask<int> on sync path:
  ┌─────────────────────────┐
  │ struct (16 bytes-ish)    │  inline value, no heap allocation
  │   _result = 42           │
  │   _obj    = null         │
  └─────────────────────────┘

ValueTask<int> on async path:
  ┌─────────────────────────┐
  │ struct                   │  references a Task<int> on the heap
  │   _result = default      │
  │   _obj    = ─────────────┼──→ Task<int> { ... }
  └─────────────────────────┘
```

The struct is on the stack (or inline in the caller's frame). The Task is allocated *only* when the operation actually went async. For frequently-cached calls, you save the allocation entirely.

### The two rules of ValueTask

#### Rule 1: don't await it twice

```csharp
ValueTask<int> vt = service.GetAsync();
int a = await vt;     // OK
int b = await vt;     // UNDEFINED behaviour
```

A `ValueTask` may be backed by an `IValueTaskSource` that's been *recycled*. Awaiting it twice may:

- Hit a freshly-pooled source that now belongs to another call.
- Read garbage data.
- Throw an obscure `InvalidOperationException`.

If you need multiple awaits, convert to `Task` first:

```csharp
var task = service.GetAsync().AsTask();
int a = await task;
int b = await task;       // safe — Task allows it
```

#### Rule 2: don't use it after `WhenAll` / `WhenAny`

`Task.WhenAll(t1, t2)` accepts `Task[]`. `ValueTask` doesn't have a direct equivalent. Convert each `ValueTask` to `Task` first via `AsTask()` — and remember that conversion costs an allocation.

If most calls return synchronously, the savings outweigh occasional `AsTask()` conversions. If most go async, just use `Task<T>` and skip the complexity.

### When to choose ValueTask

The official guidance (David Fowler / Stephen Toub):

✅ **Use ValueTask when:**
- The method's synchronous path is **frequent** (caching, buffering, "is something cached?" checks).
- The caller doesn't store the result for multiple awaits.
- You're inside the BCL or a hot-path library where every allocation matters.

❌ **Stick with Task when:**
- You're writing application code (controllers, services, DTOs).
- The method always or almost always goes async (HTTP calls, DB queries).
- The API is public and you can't enforce the no-double-await rule.

The default for application code remains `Task<T>`. Use `ValueTask<T>` deliberately, in measured hot paths.

### Real BCL examples

- **`Stream.ReadAsync`** returns `ValueTask<int>` — many reads complete synchronously from the buffer.
- **`Pipe.WriteAsync`** returns `ValueTask` — backpressure-free writes are synchronous.
- **`HttpClient.GetAsync`** returns `Task<HttpResponseMessage>` — the network call always awaits.

The BCL's choice tracks the "is the sync path common?" question.

### Common ValueTask gotcha

Inside an `async ValueTask` method, the compiler-generated state machine *might* still allocate. The optimisation only kicks in when:

1. The method completes synchronously (no `await` actually yielded).
2. The method awaits a *single* `ValueTask` and just returns its result.

For the case in this kata (sync return on cache hit, async fall-through), splitting into a sync entry point + private async method maximises the win:

```csharp
public ValueTask<int> GetWithValueTaskAsync()
{
    if (_cached is { } v) return new ValueTask<int>(v);   // pure sync
    return SlowPathAsync();                               // separate method
}

private async ValueTask<int> SlowPathAsync() { /* await ... */ }
```

The public method is non-async — no state machine, no allocation. The private method allocates only when called.

### Behaviour test

The kata's test `ValueTask_path_returns_cached_value_synchronously` proves it:

```csharp
var vt = f.GetWithValueTaskAsync();
Assert.True(vt.IsCompleted);            // already done; await would be sync
Assert.Equal(42, vt.Result);
```

`IsCompleted` is true on the synchronous path because the struct holds the value directly.

## Tradeoffs

- **Allocation savings are real but small** in absolute terms — ~50 bytes per skipped Task. Multiply by your req/sec.
- **The "no-double-await" constraint is easy to forget**, especially in code that gets refactored.
- **Profiling first**: if your bottleneck isn't allocation, ValueTask is premature optimisation.
- **Public APIs should stick with Task** — too risky to expose ValueTask's constraints to unknown callers.
- **Inside libraries (Pipelines, JSON readers, parsers)**, ValueTask is appropriate.

## Alternatives

1. **`Task.FromResult(value)`** — when you can't change the return type but want to avoid the state machine. Allocates a Task; faster than going through `async`.
2. **Cached `Task<bool>` / `Task<true>` etc.** — for boolean/well-known returns. The runtime has built-in caches.
3. **`IAsyncEnumerable<T>`** for streaming results. Different problem; uses ValueTask internally.
4. **Synchronous API** — if it's cached and fast, return `int` directly. Async is only worth it when the work is truly async-bound.

## Follow-up Questions

- What does the IL for `async Task<int> { return 1; }` actually emit?
- Why does `Task.FromResult` allocate but `ValueTask`'s sync path doesn't?
- Why does `IValueTaskSource<T>` exist? When would you implement it?
- Convert `IAsyncEnumerable<T>`'s `MoveNextAsync()` from ValueTask to Task — what's the runtime cost?
- Does `await default(ValueTask<int>)` work? What does it return? (0; it's the synchronous-completed-with-default case.)

## Common Mistakes

- Storing a `ValueTask` in a field and awaiting it across multiple methods — undefined behaviour after the first await.
- Using `ValueTask` in a public API without documenting the no-double-await rule.
- Calling `.AsTask()` and `.Result` on the same `ValueTask` — only one may consume it.
- Replacing all `Task` with `ValueTask` "for performance" without measuring — usually a wash, sometimes worse (struct copies).
- Returning `new ValueTask<int>()` (default) when you meant `new ValueTask<int>(value)` — silent zero result.
