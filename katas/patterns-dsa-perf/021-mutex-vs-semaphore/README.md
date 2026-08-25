---
id: patterns-dsa-perf/021-mutex-vs-semaphore
title: "Mutex vs SemaphoreSlim: pick the right concurrency primitive"
topic: patterns-dsa-perf
subtopic: concurrency
difficulty: mid
companies: []
tags: [mutex, semaphore, semaphoreslim, concurrency]
estimated_minutes: 18
---

## Problem

Mid-level interview question:

> "What's the difference between a Mutex and a Semaphore?"

Build a `ConnectionPool` that throttles concurrent operations to N at a time, using `SemaphoreSlim`. Then explain when you'd pick `Mutex` instead, and when neither, you'd just use `lock`.

## Clarifying Questions

- Same process or cross-process? Cross-process is the only place `Mutex` is the right answer.
- Async or sync? `SemaphoreSlim` supports `await`; `Mutex` doesn't.
- One holder at a time, or N? Mutex/lock = 1; Semaphore = N.
- Do you need fairness (FIFO), or is "best-effort" OK? Most BCL primitives are not strictly FIFO.

## Solution

```csharp
public class ConnectionPool
{
    private readonly SemaphoreSlim _gate;

    public ConnectionPool(int maxConcurrent)
    {
        _gate = new SemaphoreSlim(initialCount: maxConcurrent, maxCount: maxConcurrent);
    }

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await work(ct); }
        finally { _gate.Release(); }
    }
}
```

## Walkthrough

### The three primitives at a glance

| Primitive          | Permits  | Scope         | Async? | Cost (uncontended) |
|--------------------|:--------:|---------------|:------:|:------------------:|
| `lock` (Monitor)   | 1        | in-process    | no     | ~10 ns             |
| `SemaphoreSlim`    | N        | in-process    | yes    | ~30 ns             |
| `Mutex`            | 1        | cross-process (named) | no     | ~1 µs (kernel)     |
| `Semaphore`        | N        | cross-process (named) | no     | ~1 µs (kernel)     |

The cost difference is huge: `lock` and `SemaphoreSlim` stay in user mode (managed memory + a thin runtime layer). `Mutex` and `Semaphore` go through the OS kernel, Win32 `WaitForSingleObject` / Linux futex, which is ~100× slower per acquire/release.

### When to pick each

#### `lock` (`Monitor.Enter`)

The default choice for in-process mutual exclusion. Single permit. Synchronous (no `await`).

```csharp
private readonly Lock _gate = new();
lock (_gate) { /* critical section */ }
```

✅ Use for: protecting shared state inside one process, simple critical sections.
❌ Don't use: with `await` inside the locked region (until C# 13's `Lock`, mixing `await` and `lock` had subtle issues).

#### `SemaphoreSlim`

The modern choice when you need **either** N-permit throttling **or** an async wait. With initial count = 1, it acts as an async-friendly mutex:

```csharp
private readonly SemaphoreSlim _gate = new(1, 1);
await _gate.WaitAsync(ct);
try { /* critical section */ } finally { _gate.Release(); }
```

✅ Use for:
- Connection pool throttling (max N concurrent DB queries).
- Rate limiting in async code.
- Replacing `lock` when the body has `await`.

❌ Don't use for: cross-process coordination (it's in-process only).

The kata's `ConnectionPool` is the canonical use: limit external resource consumption to N at a time. The semaphore's count *is* the available permit count; calling `Release()` more times than you `Wait()`-ed pushes the count above `maxCount` and throws.

#### `Mutex`

Cross-process exclusion. The classic example: "only one instance of this app should run at a time".

```csharp
var mutex = new Mutex(initiallyOwned: false, name: "Global\\MyApp");
if (mutex.WaitOne(TimeSpan.Zero))
{
    try { /* run app */ } finally { mutex.ReleaseMutex(); }
}
else
{
    // another instance is running
    return;
}
```

The `Global\\` prefix makes the mutex visible to all sessions on the machine; without it, it's per-session. On Linux, `Mutex` uses a file-based fallback (Mono compatibility); it works, but cross-process semantics on Linux are quirky.

✅ Use for: single-instance app guards, cross-process resource locks (lock files).
❌ Don't use for: in-process synchronisation (use `lock` or `SemaphoreSlim`, much faster).

#### `Semaphore` (the heavy version)

Like `Mutex` but N-permit. Cross-process, named, kernel-backed. Same use cases as `Mutex` but for "at most N processes can do this thing".

In .NET application code, `SemaphoreSlim` covers 99% of needs. Reach for `Semaphore` only when you need cross-process counting: a very specific use case (e.g., capping the total number of cluster-wide workers).

### What `AbandonedMutexException` means

If a process holding a Mutex crashes without releasing it, the next thread to wait on the mutex receives `AbandonedMutexException`. The wait actually *succeeded* (you now own the mutex), but the runtime warns that the previous holder may have left shared state inconsistent. You should:

1. Decide whether to recover or fail loudly.
2. If recovering, validate or reset the shared resource.
3. Eventually call `ReleaseMutex()` like normal.

`SemaphoreSlim` doesn't have this concept: it's in-process; if a thread crashes, the AppDomain typically goes with it.

### Cancellation

`SemaphoreSlim.WaitAsync(CancellationToken)` honours cancellation:

```csharp
using var cts = new CancellationTokenSource(timeout);
await _gate.WaitAsync(cts.Token);   // throws OperationCanceledException on timeout
```

`Mutex.WaitOne` accepts a timeout but no `CancellationToken`: kernel waits don't integrate with .NET cancellation. Workaround: `WaitOne(0)` in a polling loop with cancellation checks.

### Throughput characteristics

- `SemaphoreSlim` with low contention: thousands of acquire/release per microsecond.
- `Mutex` with low contention: tens of thousands of acquire/release per second.

Two orders of magnitude. For high-throughput hot paths, never use `Mutex` for in-process synchronisation.

### What about `ReaderWriterLockSlim`?

When reads vastly outnumber writes (read:write ≥ 10:1), a reader-writer lock lets multiple readers proceed concurrently while writers get exclusive access. Useful for caches, configuration, lookup tables. Adds complexity; only worth it when measured.

### Channels: the modern producer-consumer

For producer-consumer pipelines, prefer `System.Threading.Channels` (`Channel<T>`). It's allocation-light, supports backpressure, and integrates cleanly with `await foreach`. See `patterns-dsa-perf/003-producer-consumer-channels`.

## Tradeoffs

The numbers do most of the arguing. `lock` and `SemaphoreSlim` stay in user mode at roughly 10 ns and 30 ns uncontended; `Mutex` and `Semaphore` cross into the kernel at roughly 1 µs. That is about 100× per acquire and release, so reaching for `Mutex` in-process is not a stylistic mistake but a measurable one on any hot path.

The choice then collapses into two questions. Does the lock have to cross a process boundary? If yes you are on `Mutex` or `Semaphore`, paying kernel cost because there is no alternative. If no, does the critical section contain an `await`, or do you need more than one permit? Either one means `SemaphoreSlim`; neither means `lock`, which is both the cheapest and the clearest.

`SemaphoreSlim(1, 1)` as an async mutex costs you what `lock` gives away free. Nothing enforces balance: a missing `Release()` in a `finally` deadlocks the next caller permanently, and an extra one pushes the count past `maxCount` and throws. A `lock` block cannot be unbalanced because its structure guarantees the exit. Take the semaphore when you need `await` inside, and put the `Release()` in a `finally` every time.

`Mutex` carries two properties `SemaphoreSlim` has no answer for, and one of them is a liability. Cancellation is the liability: `WaitOne` takes a timeout but no `CancellationToken`, because kernel waits do not integrate with .NET cancellation, so cooperative shutdown means polling. `AbandonedMutexException` is the useful one. A crashed holder hands you the lock plus a warning that shared state may be inconsistent, which no in-process primitive can offer, because there the crash usually took the process with it.

`ReaderWriterLockSlim` is the one to measure before adopting. Concurrent readers pay off when reads outnumber writes by 10:1 or more, and its uncontended constant factor is worse than `lock`, so below that ratio you have bought complexity and lost throughput. For producer-consumer specifically, none of these is the answer: `Channel<T>` handles queueing and backpressure with no lock in your code at all.

## Alternatives

1. **`Interlocked.Exchange` / `Interlocked.CompareExchange`**: for single-value updates without any lock.
2. **`Channel<T>`**: modern producer-consumer; replaces most `BlockingCollection<T>` use cases.
3. **`ReaderWriterLockSlim`**: when reads dominate writes by 10×+.
4. **Lock-free data structures.** `ConcurrentDictionary`, `ConcurrentQueue`: preferred over manual locking when they fit the workload.
5. **`Lock` (.NET 9+)**: dedicated lock object that the JIT specialises. Faster than `lock(object)`.

## Follow-up Questions

- Why does `SemaphoreSlim.WaitAsync` allocate a `Task`? When does it allocate vs return a synchronous result?
- A `SemaphoreSlim` is created with `(2, 4)`. What does that mean?
- Why does `Mutex` need a name to be cross-process?
- What does `WaitHandle.WaitAny` do, and which primitives implement it?
- For 100 concurrent HTTP calls throttled to 10 at a time, why is `SemaphoreSlim` the right tool?

## Common Mistakes

- Using `Mutex` inside a single process: 100× slower than `lock`.
- Forgetting `try/finally` around `_gate.Release()`: exception leaks the permit, eventual deadlock.
- Calling `Release()` more times than `Wait()`: semaphore overshoots `maxCount`, throws.
- Using `lock` around `await` (pre-C# 13): incorrect re-entrancy semantics.
- Exposing the semaphore externally: anyone can `Release` and break invariants.
- Setting `maxCount` low and seeing throughput collapse: measure capacity before constraining.
