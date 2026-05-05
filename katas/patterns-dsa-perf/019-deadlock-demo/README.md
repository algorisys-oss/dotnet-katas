---
id: patterns-dsa-perf/019-deadlock-demo
title: "Construct a deterministic deadlock — and explain three ways to fix it"
topic: patterns-dsa-perf
subtopic: concurrency
difficulty: mid
companies: []
tags: [deadlock, lock, monitor, concurrency, thread]
estimated_minutes: 25
---

## Problem

Common Mid/Senior question:

> "What is a deadlock? Write pseudo-code showing how two threads can deadlock."

Build a money-transfer scenario that **deadlocks reliably** when two threads try to transfer between the same two accounts in opposite directions. Then fix it three different ways.

## Clarifying Questions

- Is `lock` (`Monitor`) acceptable, or does the team prefer `SemaphoreSlim`?
- Can we change the locking *order* (the canonical fix), or are we stuck with existing per-account locks?
- Do operations need to be wait-free, or is a few ms of contention fine?
- How do you want to detect deadlock in production — timeout, deadlock detection thread, or just stack dumps?

## Solution

```csharp
public class BankAccount
{
    public string Name { get; }
    public decimal Balance { get; private set; }
    public readonly Lock Mutex = new();
    // ...
}

// FIX 1: deterministic lock order — sort by stable key, lock in same order from any thread.
public static void TransferOrdered(BankAccount from, BankAccount to, decimal amount)
{
    var (first, second) = string.CompareOrdinal(from.Name, to.Name) < 0
        ? (from, to)
        : (to, from);

    lock (first.Mutex)
    lock (second.Mutex)
    {
        from.Withdraw(amount);
        to.Deposit(amount);
    }
}
```

## Walkthrough

### Why two threads can deadlock

A deadlock needs four conditions (Coffman conditions), all true at once:

1. **Mutual exclusion** — locks are exclusive (one holder at a time).
2. **Hold-and-wait** — threads hold one lock while waiting for another.
3. **No preemption** — locks aren't yanked away; they're released voluntarily.
4. **Circular wait** — Thread A waits for a lock held by B; B waits for a lock held by A.

Break **any one** condition and you can't deadlock.

### The classic example: two accounts, two threads, opposite order

```text
Thread 1: Transfer A → B            Thread 2: Transfer B → A
─────────────────────                ─────────────────────
1. lock A    ✓                       1. lock B    ✓
2. lock B    ⏳ (Thread 2 holds B)    2. lock A    ⏳ (Thread 1 holds A)

   ↓                                    ↓
   Both threads hang forever.
```

The kata's `Two_threads_locking_in_opposite_order_can_deadlock` test reproduces this with a 100ms timeout — the transfer doesn't complete, proving the deadlock.

### Fix 1: deterministic lock order (the canonical answer)

If every thread always locks accounts in the same order — say, alphabetically by name — circular wait becomes impossible. No matter which transfer direction, both threads grab the *same* lock first.

```csharp
var (first, second) = string.CompareOrdinal(from.Name, to.Name) < 0
    ? (from, to)
    : (to, from);
lock (first.Mutex)
lock (second.Mutex) { ... }
```

This breaks **circular wait** — there's a global ordering on locks, and you can only acquire higher-ordered locks while holding lower-ordered ones. With 100 concurrent transfers in the kata's stress test, none deadlock.

The cost: a comparison per transfer. Negligible.

### Fix 2: `Monitor.TryEnter` with timeout (deadlock detection by retry)

If you can't reorder, try to acquire each lock with a deadline. Failure means "someone else has it; back off and retry":

```csharp
bool gotFirst = Monitor.TryEnter(from.Mutex, attemptMs);
if (!gotFirst) continue;             // retry the loop
bool gotSecond = Monitor.TryEnter(to.Mutex, attemptMs);
if (!gotSecond) { Monitor.Exit(from.Mutex); continue; }
// ... do work ...
```

This breaks **hold-and-wait** by giving up the held lock when the second can't be acquired. Two threads in the deadlock scenario will both fail their second `TryEnter`, release the first, and retry. Eventually one wins outright.

Trade: livelock risk if both threads retry in lockstep. Mitigate with random backoff between retries.

### Fix 3: lock-free / single-lock design

Sometimes the right fix isn't *how* you take locks — it's redesigning so you don't need two. Options:

- **One global lock for "the bank"** (simple, doesn't scale to many concurrent transfers).
- **Optimistic concurrency** — read both balances, prepare the change, atomically commit; retry on conflict. Standard in EF Core (rowversion).
- **Message-driven** — serialise transfers through a single queue / actor; no shared state.
- **Database transactions** — push the whole problem to the DB, which has its own deadlock detector.

### Detection in production

`lock` blocks forever. Production code should rarely use bare `lock` for cross-resource operations. Instead:

- `Monitor.TryEnter(obj, timeout)` with a timeout that's larger than any legitimate hold.
- `SemaphoreSlim.WaitAsync(ct)` with a `CancellationToken` that's tied to a deadline.
- Database deadlock detection (`SQL Server Error 1205`) and retry policies (Polly).

In .NET, deadlocks don't trigger any built-in exception. The thread just sits in `WaitForSingleObjectEx`. Diagnose via:

- `dotnet-stack` or `dotnet-dump` to capture thread stacks.
- Visual Studio "Parallel Stacks" window — visually shows lock graphs.
- ETW / dotnet-trace events for `Lock` contention.

### Why `lock(this)` and `lock(typeof(T))` are bad

You'll see code like `lock (this) { ... }` or `lock (typeof(BankAccount)) { ... }`. Both are dangerous:

- `lock (this)` — outside code can also lock on your instance, creating cross-class deadlocks you can't predict.
- `lock (typeof(T))` — the type object is shared globally; locking on it serialises *every* instance.

Always lock on a **private, dedicated** object: `private readonly Lock _mutex = new();` (`System.Threading.Lock` in .NET 9+) or `private readonly object _mutex = new();` (pre-9).

### `Lock` (.NET 9) vs `object`

.NET 9 introduced `System.Threading.Lock` — a dedicated lock object that's faster than `lock(object)` because the JIT specialises it. The kata uses `Lock`. For pre-9 code, `object` is fine.

## Tradeoffs

- **Ordered locks are the cleanest fix** when you control the lock acquisition sites. Push the ordering responsibility into a helper method to keep call sites simple.
- **`TryEnter` with retry** works when ordering is impractical (e.g., third-party code locks in opposite order). Costs more — retries + potential livelock.
- **Single global lock** is simplest but kills scalability when traffic grows.
- **Optimistic concurrency** scales beautifully but rejects on contention; need retry policy on top.
- **Database transactions** are the right abstraction for money transfers in real systems — let the DB handle isolation.

## Alternatives

1. **`SemaphoreSlim`** — instead of `lock`, supports async waits and `WaitAsync(ct)`. Use when you need cancellable acquisition.
2. **`ReaderWriterLockSlim`** — many readers / one writer. Useful when reads vastly outnumber writes.
3. **`Interlocked.CompareExchange`** — lock-free atomic update of a single 32/64-bit value. For counters, flags, single-pointer state.
4. **Software Transactional Memory (`Stm.NET`)** — research-grade; rarely seen in production.
5. **Actor model (Akka.NET, Orleans)** — eliminate shared state by serialising messages per actor.

## Follow-up Questions

- Why is `lock(this)` an anti-pattern?
- Show the order in which `lock` releases happen if an exception is thrown inside the body. (Reverse order; works because `lock` compiles to `try/finally`.)
- What happens if Thread.Abort is called on a thread holding a lock? (Pre-.NET 5: lock released; .NET 5+: ThreadAbort is removed.)
- How does SQL Server detect deadlocks differently from in-process locks? (Wait-for graph; chooses a victim; throws Error 1205.)
- Convert the deadlock demo to use `SemaphoreSlim` with `await`. What changes?

## Common Mistakes

- Locking accounts in caller-supplied order (the deadlock setup). Always sort by stable key inside the helper.
- `lock (this)` or `lock (typeof(T))` — exposes locks to outside callers.
- Calling out to user code while holding a lock — invites unknown waits and re-entrancy bugs.
- Holding a lock across an `await` — until C# 13's `Lock.EnterScope`, this didn't even compile cleanly. Even now: re-entrancy and SyncContext issues.
- Catching exceptions inside the lock body and continuing — leaves shared state in an inconsistent partial-update state.
- Using a `bool` "isLocked" flag instead of a real lock — race conditions on the flag itself.
