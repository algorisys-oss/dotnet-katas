---
id: core/017-idisposable-using
title: "What does IDisposable + the using statement actually do? When do you need a finalizer?"
topic: core
subtopic: resources
difficulty: mid
companies: []
tags: [idisposable, using, finalizer, dispose-pattern, async-disposable]
estimated_minutes: 20
---

## Problem

Common Mid-Senior interview asks:

1. **What does the `IDisposable` interface and the `using` statement do?**
2. **When do you need a finalizer (`~MyClass`)?**
3. **What's `IAsyncDisposable` and when do you use it?**

Build:

- A managed-only `IDisposable` (the 90 % case).
- A native-resource `IDisposable` with the full Dispose pattern + finalizer.
- An `IAsyncDisposable` for async cleanup.

Show how `using` translates to `try/finally` and what happens if you forget to dispose.

## Clarifying Questions

- Does the resource hold native handles (file, socket, native pointer) — or only managed objects?
- Is `Dispose` cheap and safe to call twice? Should be (idempotency).
- Is async cleanup needed? (`HttpClient`, EF Core `DbContext` 8+ both support `IAsyncDisposable`.)
- Inheritance involved? Affects whether `Dispose` is virtual.

## Solution

```csharp
// 1. Managed-only — the common 90 % case.
public class FileLockManaged : IDisposable
{
    public bool Disposed { get; private set; }
    public void Dispose()
    {
        if (Disposed) return;        // idempotent
        // release managed resources here
        Disposed = true;
    }
}

// 2. Full pattern with finalizer — only when you hold native handles.
public class FileHandleNative : IDisposable
{
    public bool Disposed { get; private set; }

    protected virtual void Dispose(bool disposing)
    {
        if (Disposed) return;
        if (disposing) { /* release managed (other IDisposables) */ }
        // release unmanaged (native pointers) — runs in BOTH cases
        Disposed = true;
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);   // we cleaned up; skip finalizer
    }

    ~FileHandleNative() => Dispose(disposing: false);
}

// 3. Async — for resources that need awaitable cleanup.
public class AsyncResource : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await SomeAsyncCleanup();
    }
}
```

## Walkthrough

### What `using` actually compiles to

```csharp
using (var f = new FileLockManaged("x")) { /* body */ }
```

becomes:

```csharp
{
    var f = new FileLockManaged("x");
    try
    {
        /* body */
    }
    finally
    {
        if (f != null) f.Dispose();
    }
}
```

That's it. `using` is `try/finally` syntactic sugar that guarantees `Dispose` runs whether the body completes normally, throws, or returns early. The kata's `Using_block_disposes_on_exception_too` test proves this — a thrown exception inside the block still triggers Dispose.

The `using var f = ...;` form (without braces, .NET 8+) extends the dispose to the end of the enclosing scope.

### When do you need a finalizer?

A finalizer (`~ClassName`) runs when the GC is about to collect the object. It exists for **one** purpose: a last-resort cleanup of *unmanaged* resources when the developer forgot to call `Dispose`.

**You need a finalizer only if your class directly owns an unmanaged handle** — a raw pointer, a P/Invoke handle, an OS resource not wrapped in another `IDisposable`. In modern .NET, this is rare — the BCL types (`SafeFileHandle`, `Stream`, `SqlConnection`) already wrap their native bits in `SafeHandle`, which has its own finalizer. So your class can just hold a `SafeFileHandle` and skip the finalizer entirely.

If you don't have unmanaged resources, **don't write a finalizer**. Finalizers cost:

- An extra GC pass — the finalizer runs on a dedicated thread before the object can be reclaimed, delaying collection by a generation.
- Subtle ordering issues — finalizers can run on any thread, after the object's other resources are already finalized.

### Why the `Dispose(bool disposing)` pattern

The two paths into cleanup look almost identical but differ in one critical way:

```text
                    Dispose() called?     Finalizer runs?     Managed cleanup safe?
─────────────────  ──────────────────    ────────────────    ──────────────────────
Dispose path             yes                    no                  YES
Finalizer path           no                     yes                 NO ← can't touch managed!
```

When the finalizer runs, **other managed objects you reference may already be finalized**. Touching them can throw or corrupt state. So the `disposing` boolean tells you which path you're on:

- `disposing = true` (called from `Dispose`): release managed AND unmanaged.
- `disposing = false` (called from finalizer): release unmanaged only.

The `GC.SuppressFinalize(this)` call inside `Dispose` tells the runtime "I cleaned up properly, don't bother running my finalizer". It saves the GC pass.

### `IAsyncDisposable` — when async cleanup matters

Some resources need awaitable shutdown — flush a network buffer, close a Redis connection cleanly, commit a transaction. `IDisposable.Dispose` is synchronous; if your cleanup needs `await`, you've got two options:

```csharp
// Bad — blocks the thread:
public void Dispose() { CleanupAsync().GetAwaiter().GetResult(); }

// Good — implement IAsyncDisposable:
public async ValueTask DisposeAsync() { await CleanupAsync(); }
```

Use `await using (var x = ...) { ... }` for async-disposable resources. It compiles to `try/finally` with `await x.DisposeAsync()` in the finally.

`HttpClient`, `EF Core DbContext` (8+), `RedisConnection`, `Stream` (5+) — all support `IAsyncDisposable`.

### What if you forget `using`?

The Dispose method never runs *deterministically*. The object eventually becomes unreachable, the GC collects it, and:

- If there's a finalizer → it runs (eventually, on the finalizer thread). Unmanaged resources get freed late.
- If no finalizer → no cleanup runs. **Connections leak. File handles leak. Memory leaks.**

The kata's `Forgetting_using_does_not_deterministically_dispose` test creates 3 objects without disposing — the dispose count is 0. In production this manifests as "we ran out of database connections after 24 hours of uptime".

The pattern: **always wrap `IDisposable`s in `using`**. Static analysers (CA2000) flag missed disposes. Trust them.

### Idempotency — `Dispose` should be safe to call twice

The `if (Disposed) return;` early-out is mandatory. Without it, a double-dispose can:

- Free the same handle twice (potential heap corruption).
- Throw `ObjectDisposedException` from a re-entered cleanup.

The kata's `Calling_Dispose_twice_is_safe` test enforces this. It's not optional.

## Tradeoffs

- **Managed-only Dispose is the 90 % case.** Don't overcomplicate with the full pattern + finalizer when you have no native handles.
- **`SafeHandle` is the modern way to wrap native resources.** It has its own finalizer; you don't need one.
- **Finalizers run non-deterministically and on the finalizer thread.** Do as little as possible inside them.
- **`using var` (declaration form) is cleanest** for top-level locals; classic `using (...)` for narrow scopes.
- **Async dispose adds complexity** — only use when you genuinely need awaitable cleanup.

## Alternatives

1. **`SafeHandle`** — the BCL's pre-built finalizer-aware wrapper for OS handles. Use this instead of writing your own finalizer.
2. **Reference counting / RAII patterns from C++** — not idiomatic in C#. Stick to `using`.
3. **`try/finally` directly** — what `using` compiles to. Use only when the resource doesn't implement `IDisposable`.
4. **`IAsyncDisposable.DisposeAsync` returning `ValueTask`** — synchronous-completion fast path; less allocation than `Task`.

## Follow-up Questions

- A class implements both `IDisposable` and `IAsyncDisposable`. Which one does `await using` call?
- Why is `GC.SuppressFinalize(this)` important inside `Dispose`?
- A finalizer is *only* called if the object becomes unreachable without `Dispose` being called. What happens during `Environment.FailFast` or process kill?
- Why is `Dispose(false)` (called from finalizer) restricted from touching other managed objects?
- How do you implement Dispose on a struct? (You don't directly — but `using` works for structs that implement `IDisposable`.)

## Common Mistakes

- Implementing `IDisposable` with a finalizer when you have no native resources — wasteful.
- Forgetting `GC.SuppressFinalize` — finalizer runs even after explicit Dispose.
- Touching managed objects from inside the finalizer path — they may already be finalized.
- Throwing from `Dispose` — turns "cleanup forgot one thing" into "process crashes", swallowing the original exception.
- Using `using` on a `null` reference — compiles fine, runs fine because `using` checks for null. Common false-alarm in code review.
- Calling `Dispose` synchronously on async-disposable types like `DbContext` 8+ — works but blocks the thread.
