---
id: patterns-dsa-perf/020-concurrent-collections
title: "ConcurrentDictionary vs Dictionary+lock — when each one wins"
topic: patterns-dsa-perf
subtopic: concurrency
difficulty: mid
companies: []
tags: [concurrency, concurrentdictionary, lock, atomic, contention]
estimated_minutes: 20
---

## Problem

Mid-level interview question:

> "How do you use `ConcurrentDictionary`, and why is it preferred over a `Dictionary` with a lock in highly concurrent scenarios?"

Build three counters:

1. `UnsafeCounter` — plain `Dictionary` with no synchronisation. Show it loses updates.
2. `LockedCounter` — `Dictionary` + `lock`. Correct but a single point of contention.
3. `ConcurrentCounter` — `ConcurrentDictionary` with `AddOrUpdate`. Correct and lower contention.

Run all three under 50 threads × 1000 increments and verify the final counts.

## Clarifying Questions

- Read-heavy or write-heavy workload? Affects the right choice.
- Do you need atomic read-modify-write, or just thread-safe reads?
- Is the key set bounded or unbounded? Affects memory.
- What's the contention shape — one hot key or many keys?

## Solution

```csharp
public class ConcurrentCounter
{
    private readonly ConcurrentDictionary<string, int> _counts = new();

    public void Increment(string key) =>
        _counts.AddOrUpdate(
            key,
            addValueFactory: _ => 1,
            updateValueFactory: (_, v) => v + 1);

    public int Get(string key) => _counts.GetValueOrDefault(key);
}
```

## Walkthrough

### Why a plain Dictionary is unsafe

`Dictionary<K, V>` is **not thread-safe**. Concurrent writers can:
- Corrupt the internal buckets array (concurrent grow → AccessViolation in worst case).
- Lose updates (read 5, +1, write 6 — but another thread also read 5 and wrote 6, instead of 7).
- Throw `InvalidOperationException` ("Collection was modified") on enumeration.

The kata's `Unsafe_counter_loses_increments_under_concurrency` test shows the lost-updates pattern: 50,000 expected, observed value is some smaller number.

### `Dictionary` + `lock` — correct but coarse

```csharp
private readonly Dictionary<string, int> _counts = new();
private readonly Lock _gate = new();

public void Increment(string key)
{
    lock (_gate)
    {
        _counts[key] = _counts.GetValueOrDefault(key) + 1;
    }
}
```

Every operation takes the same lock. Correct under any concurrency. But:

- **Single point of contention.** 50 threads all queue for one lock.
- **Reads block on writes** and vice versa, even when keys don't overlap.
- **Long operations under lock** delay all other access. If you ever call out to user code under the lock, you can deadlock.

For low-traffic scenarios (a config map, infrequent updates), this is perfectly fine and easier to reason about than `ConcurrentDictionary`.

### `ConcurrentDictionary` — fine-grained locking

`ConcurrentDictionary<K, V>` partitions its internal storage into multiple lock-protected buckets. By default it uses `4 × ProcessorCount` lock partitions. Operations on different keys (mapped to different partitions) proceed in parallel.

```text
ConcurrentDictionary internals (simplified):

  Lock 0  ─→ buckets[0..n/4]
  Lock 1  ─→ buckets[n/4..n/2]
  Lock 2  ─→ buckets[n/2..3n/4]
  Lock 3  ─→ buckets[3n/4..n]

Thread A writes "alpha" (hash → lock 0)  ←─ Thread B writes "zulu" (hash → lock 3)
Both proceed in parallel — different locks.
```

For the same key, two threads still serialise on the same partition lock. So `ConcurrentDictionary` shines when:

- Your workload spreads across many keys (the typical case).
- You're hitting a small set of hot keys, in which case it's no better than `lock` on a `Dictionary`.

### Atomic read-modify-write

The crucial method is `AddOrUpdate`:

```csharp
_counts.AddOrUpdate(
    key,
    addValueFactory: k => 1,        // called if key absent
    updateValueFactory: (k, v) => v + 1);  // called if key present, with current value
```

Both factories run **inside the partition lock**, so the entire read-then-modify happens atomically. Two threads incrementing the same key will see the right intermediate values. Correctness guaranteed.

The naive equivalent — `if (TryGetValue) { update; } else { Add; }` — is **not** atomic on `ConcurrentDictionary` either. Always use `AddOrUpdate` for read-modify-write.

### Other useful methods

- **`GetOrAdd(key, valueFactory)`** — atomic "get or insert if missing". The factory may run *more than once* under contention; ensure it has no side effects.
- **`TryAdd(key, value)`** — returns false if key already exists.
- **`TryRemove(key, out value)`** — returns the removed value.
- **`TryUpdate(key, newValue, comparisonValue)`** — CAS-like update; succeeds only if current value matches `comparisonValue`.

### Iteration semantics

`foreach` on `ConcurrentDictionary` is **safe** during concurrent modification — but it gives a *snapshot* that may include or exclude in-flight updates. Use it for stats/debugging, not transactional reads.

`Count` is **not** O(1) — it locks every partition to compute. For an estimate, use `Count` sparingly or maintain a separate counter.

### Performance comparison

For 50 threads × 1000 increments to one hot key:

```text
Dictionary + lock:    ~serial. Throughput ≈ 1 thread's worth.
ConcurrentDictionary: ~serial on same key (same partition lock).
                      No advantage; sometimes slower due to more bookkeeping.
```

For 50 threads × 1000 increments spread across 50 keys:

```text
Dictionary + lock:    serial; one global bottleneck.
ConcurrentDictionary: ~50× parallel; keys hash to different partitions.
                      Throughput approaches N × single-thread.
```

So the choice is workload-dependent. For "many keys, many readers, many writers" — `ConcurrentDictionary` wins. For "single hot resource" — either works; pick simpler.

### Other concurrent collections

| Collection                        | Use case                                              |
|-----------------------------------|-------------------------------------------------------|
| `ConcurrentDictionary<K, V>`      | Concurrent keyed lookup + update                      |
| `ConcurrentBag<T>`                | Producer-consumer of unordered items (per-thread cache) |
| `ConcurrentQueue<T>`              | FIFO; `Enqueue` / `TryDequeue`                        |
| `ConcurrentStack<T>`              | LIFO; `Push` / `TryPop`                               |
| `BlockingCollection<T>`           | Bounded buffer, blocking semantics                    |
| `Channel<T>` (`System.Threading.Channels`) | Modern async producer-consumer; preferred for new code |

For new producer-consumer pipelines, `Channel<T>` is the modern answer (see `patterns-dsa-perf/003-producer-consumer-channels`).

## Tradeoffs

- **`ConcurrentDictionary` for many-keys workloads.** It's the right default for any cache / counter / state map under concurrency.
- **`Dictionary + lock` for low-traffic** state. Easier to reason about; one lock to grep for.
- **Lock factories run inside the partition lock** — keep them fast and side-effect-free.
- **`Count` is expensive on `ConcurrentDictionary`.** Don't read it in a tight loop.
- **`GetOrAdd`'s factory may run more than once.** If the factory has side effects (DB write, file create), wrap in `Lazy<T>` or use AddOrUpdate semantics.

## Alternatives

1. **`ImmutableDictionary` with copy-on-write** — every update returns a new dictionary. Lock-free reads (the snapshot is immutable). Allocates per write; right when reads vastly dominate.
2. **`Interlocked.Increment` on `int[]`** — when the key set is small and known, skip the dictionary entirely.
3. **Sharded counters** — each thread maintains its own count, sum at read time. Best for write-only workloads.
4. **Lock-striping** — manual array of `Lock` objects keyed by hash. What `ConcurrentDictionary` does internally.

## Follow-up Questions

- Why does `GetOrAdd`'s factory run more than once under contention? When does this matter?
- For 1 million distinct keys with 1000 writes each, what's the difference between `Dictionary + lock` and `ConcurrentDictionary` in throughput?
- How would you implement a thread-safe LRU cache? (Hint: `ConcurrentDictionary` plus a separate eviction policy — see `patterns-dsa-perf/002`.)
- Why is `ConcurrentBag` faster than `ConcurrentQueue` for some workloads but slower for others?
- What's the difference between `ConcurrentDictionary.Count` and `ConcurrentDictionary.Keys.Count`?

## Common Mistakes

- Using `Dictionary` from multiple threads without locking — silent corruption, eventual crashes.
- Doing `if (dict.ContainsKey(k)) v = dict[k];` on `ConcurrentDictionary` — race between check and access. Use `TryGetValue`.
- `dict[key] = dict[key] + 1` on `ConcurrentDictionary` — looks fine but isn't atomic. Use `AddOrUpdate`.
- Holding the lock around expensive work (HTTP calls, DB queries). Single point of stall.
- `GetOrAdd` with an expensive factory — the factory may run multiple times. Wrap result in `Lazy<T>` if construction must be once.
- Reading `dict.Count` in a hot path — locks every partition.
