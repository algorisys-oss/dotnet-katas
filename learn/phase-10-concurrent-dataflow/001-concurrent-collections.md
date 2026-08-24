---
id: "phase-10/001-concurrent-collections"
title: "The Concurrent Collections, and What They Actually Guarantee"
phase: 10
sequence: 1
difficulty: "intermediate"
tags: ["concurrent-collections", "concurrentdictionary", "thread-safety"]
prerequisites: ["phase-08/001-atomicity-and-interlocked"]
estimated_minutes: 13
---

## Concept

`System.Collections.Concurrent` gives you four types, each with a different internal strategy
and a different set of promises:

| Type | Strategy | Guarantee |
|---|---|---|
| `ConcurrentDictionary<K,V>` | lock-free reads, striped locks on write | each operation atomic |
| `ConcurrentQueue<T>` | lock-free linked segments | FIFO, each operation atomic |
| `ConcurrentStack<T>` | lock-free, CAS on head | LIFO, each operation atomic |
| `ConcurrentBag<T>` | thread-local lists + stealing | **no order at all** |
| `BlockingCollection<T>` | wraps the above + semaphores | blocking add/take, bounded |

The word "atomic" applies to each **method call**, never to a sequence of them. `TryGetValue`
followed by `TryAdd` is two atomic operations with a race between them. That is why the
composite methods — `GetOrAdd`, `AddOrUpdate`, `TryUpdate`, `TryRemove` — exist: they are the
atomic versions of the compound operations you would otherwise write by hand.

Enumeration is a **weakly consistent snapshot**: it will not throw if the collection is
modified during iteration (unlike `Dictionary`), but it may or may not include concurrent
changes.

## Key Insight

> Each method is atomic; two methods are not. Any read-then-write pattern needs the composite
> method, not two calls.

## Experiment

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;

var dict = new ConcurrentDictionary<string, int>();

// GetOrAdd's factory can run MORE THAN ONCE for the same key — only one result wins.
var factoryCalls = 0;
Parallel.For(0, 32, _ => dict.GetOrAdd("shared", _ => { Interlocked.Increment(ref factoryCalls); Thread.Sleep(1); return 1; }));
Console.WriteLine($"GetOrAdd factory ran {factoryCalls} time(s) for one key; stored value = {dict["shared"]}");

// Count and ToArray take EVERY stripe lock — they are not cheap.
var big = new ConcurrentDictionary<int, int>(Enumerable.Range(0, 200_000).Select(i => new KeyValuePair<int, int>(i, i)));
var sw = Stopwatch.StartNew();
for (var i = 0; i < 200_000; i++) _ = big.Count;
Console.WriteLine($"200,000 × .Count      : {sw.ElapsedMilliseconds,4} ms");
sw.Restart();
for (var i = 0; i < 200_000; i++) _ = big.ContainsKey(12345);
Console.WriteLine($"200,000 × .ContainsKey: {sw.ElapsedMilliseconds,4} ms");

// ConcurrentBag has no ordering — not FIFO, not LIFO, not anything.
var bag = new ConcurrentBag<int>();
Parallel.For(0, 10, i => bag.Add(i));
Console.WriteLine($"bag order  : {string.Join(",", bag)}");

var queue = new ConcurrentQueue<int>();
for (var i = 0; i < 10; i++) queue.Enqueue(i);
Console.WriteLine($"queue order: {string.Join(",", queue)}");

// Enumerating while writing does NOT throw.
var live = new ConcurrentDictionary<int, int>(Enumerable.Range(0, 1000).Select(i => new KeyValuePair<int, int>(i, i)));
var writer = Task.Run(() => { for (var i = 1000; i < 5000; i++) live[i] = i; });
var counted = live.Count(_ => true);
await writer;
Console.WriteLine($"enumerated {counted} while writing — no exception thrown");
```

## Expected Output

```
GetOrAdd factory ran 13 time(s) for one key; stored value = 1
200,000 × .Count      :  108 ms
200,000 × .ContainsKey:    7 ms
bag order  : 7,6,3,5,9,2,8,1,4,0
queue order: 0,1,2,3,4,5,6,7,8,9
enumerated 5000 while writing — no exception thrown
```

Three things to sit with. The `GetOrAdd` factory ran **thirteen times** for a single key —
the stored value is consistent, but the factory is not called once. `.Count` is **an order of
magnitude** more expensive than `.ContainsKey`, because it takes every stripe lock while
`ContainsKey` takes none. And the bag returned neither insertion nor reverse order — it has
no ordering to return.

## Challenge

1. Put a `Console.WriteLine` side effect in a `GetOrAdd` factory and run it under contention.
   Then rewrite it to be safe using `Lazy<T>` as the stored value. Why does that fix it?
2. Measure `ConcurrentBag` versus `ConcurrentQueue` for a pure producer/consumer workload
   where different threads add and take. Then measure where the *same* thread does both.
   Explain the reversal.
3. Build a bounded producer/consumer with `BlockingCollection<T>` and one with `Channel<T>`.
   Count the threads each one blocks.

## Deep Dive

**`ConcurrentDictionary` is not always the right answer.** If reads dominate overwhelmingly
and writes are rare bulk replacements, an immutable dictionary swapped with
`Interlocked.Exchange` (phase 08) is faster for readers and simpler. If the dictionary is
written once at startup and only read afterwards, a plain `Dictionary` is fastest of all —
concurrent reads of an unmodified dictionary are safe.

**`ConcurrentBag` is specialised, not general.** Each thread has its own local list, so
`Add` and `Take` on the *same* thread are extremely fast with no contention at all. Only when
a thread's local list is empty does it steal from another. That makes it excellent for
"each worker produces and consumes its own items" — an object pool — and mediocre for a
handoff between distinct producer and consumer threads, where every take is a steal.

**`BlockingCollection<T>` is the older producer/consumer type** and it does what its name
says: `Take()` blocks a thread when empty, `Add()` blocks when full. That is correct for a
dedicated-thread pipeline and wrong for async code, where blocking a pool thread is the
phase 05 problem. `Channel<T>` is its async replacement — the next kata.

**`GetOrAdd` with a `Lazy<T>` value** is the standard fix for expensive or side-effecting
factories:

```csharp
var lazy = dict.GetOrAdd(key, _ => new Lazy<Value>(() => Expensive(), LazyThreadSafetyMode.ExecutionAndPublication));
return lazy.Value;
```

The `Lazy` allocations may be duplicated, but only one `Lazy` is stored, and `Lazy` itself
guarantees its factory runs exactly once.

## Common Mistakes

- **Side effects in `GetOrAdd` / `AddOrUpdate` factories.** They can run repeatedly.
- **`.Count` in a hot loop or a log line.** It takes every lock.
- **`ConcurrentBag` when you needed a queue.** It has no ordering guarantee whatsoever.
- **Assuming a concurrent collection makes your logic thread-safe.** It makes each call
  thread-safe.
- **`BlockingCollection` in async code.** Blocks pool threads.
