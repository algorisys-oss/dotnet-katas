---
id: patterns-dsa-perf/002-lru-cache
title: "Implement an LRU cache with O(1) Get and Put in C#"
topic: patterns-dsa-perf
subtopic: dsa
difficulty: senior
companies: [Amazon, Flipkart, Microsoft, Swiggy]
tags: [lru, cache, linkedlist, dictionary, data-structures]
estimated_minutes: 35
---

## Problem

> Design a class `LruCache<TKey, TValue>` with a fixed capacity. Support two operations, both in **O(1) amortised** time:
>
> - `bool TryGet(TKey key, out TValue value)` — mark the key as most-recently-used if present.
> - `void Put(TKey key, TValue value)` — insert or update. If the cache is at capacity, evict the least-recently-used key.

Constraints the interviewer will add, in order, once you pass the basic test:

1. Make it generic and accept custom `IEqualityComparer<TKey>`.
2. Make it thread-safe.
3. Emit an eviction callback.
4. Prove that both operations are O(1), not O(capacity) or O(log n).

## Clarifying Questions

- Is capacity fixed at construction, or can it resize? (Resizing usually means "evict until we fit".)
- TTL (time-based expiry) or purely recency? The LRU name implies pure recency.
- Thread-safe from the start, or only after we have a correct single-threaded version?
- What should `TryGet` on an absent key return — `default(TValue)` or throw? (`TryGet` pattern is the C# idiom.)

## Solution

```csharp
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _order = new();   // head = most recent, tail = least recent

    private readonly record struct Entry(TKey Key, TValue Value);

    public LruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(capacity, comparer);
    }

    public int Count => _map.Count;

    public bool TryGet(TKey key, out TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
        value = default!;
        return false;
    }

    public void Put(TKey key, TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            node.Value = new Entry(key, value);
            _order.AddFirst(node);
            return;
        }

        if (_map.Count == _capacity)
        {
            var lru = _order.Last!;
            _order.RemoveLast();
            _map.Remove(lru.Value.Key);
        }

        var newNode = new LinkedListNode<Entry>(new Entry(key, value));
        _order.AddFirst(newNode);
        _map.Add(key, newNode);
    }
}
```

Thread-safe variant (Constraint 2): wrap every public method in a `lock (_gate)`, where `_gate` is a private `object`. Reader/writer locks don't help here because even `TryGet` mutates the list order — both paths write.

## Walkthrough

The canonical LRU is the classic **hash map + doubly-linked list** combo. Each gets us one half of O(1):

- `Dictionary<TKey, ...>` — O(1) membership and key→node lookup.
- `LinkedList<Entry>` — O(1) remove-anywhere and add-at-head, *given* we already have the node.

The trick is linking them: the dictionary maps **key → node pointer**, so you can `O(1)` jump to the node and unlink/relink it in the list without a linear scan.

```text
map
  "a" ──┐         ┌──► HEAD
  "b" ──┼─► [a]◄─►[b]◄─►[c]◄─►[d] ◄── TAIL (LRU)
  "c" ──┤
  "d" ──┘

TryGet("c")  →  map["c"] is the node.
                Remove node from wherever it is, AddFirst.
                Dictionary key unchanged, reference same node.

Put("e") when full  →  evict tail (key "a"):  map.Remove("a"), list.RemoveLast
                       AddFirst new node for "e".
```

Why `LinkedList<T>` and not a custom struct? `LinkedList<T>` stores `LinkedListNode<T>` heap objects, giving us stable references. The dictionary must hold **pointers into the list** that survive reordering — raw indices wouldn't, and struct-based lists (`List<T>`) reshuffle on remove.

**Why both `Remove` then `AddFirst` for `TryGet`?** `LinkedList<T>` has no "move to head" primitive. Two operations, both O(1) when you have the node; net still O(1).

**Why `LinkedListNode<Entry>` stores the key too?** On eviction, we need to remove the entry from the dictionary — and we only hold the tail node. Storing the key in the node lets us look it up in O(1) during eviction.

**Why capacity pre-sized on the dictionary?** Dictionary resize copies O(n). Pre-sizing to capacity means no rehash during steady-state.

## Tradeoffs

- **Custom struct intrusive linked list** (write your own `_next`/`_prev` on the entry type): saves one heap allocation per entry vs. `LinkedListNode<T>`. Worth it in tight hot paths; almost never worth the loss of readability otherwise.
- **`ConcurrentDictionary` + lock-free list**: tempting for thread safety, but atomic recency update across both structures needs coordination — you end up with a `lock` anyway. Stick with coarse-grained locking; benchmark before chasing lock-free.
- **Approximate LRU (CLOCK / LFU / ARC)**: once you're caching millions of entries, pure LRU's per-access list shuffle is real overhead. Big real-world caches (HikariCP-era JVM ones, caffeine, foundationdb) use these. Out of scope for a 35-minute interview but worth naming.
- **`IMemoryCache` already exists.** For production you usually want it. Interviewers ask you to implement from scratch to test understanding, not production readiness.

## Alternatives

1. **`OrderedDictionary` + hashmap.** .NET has `OrderedDictionary` since .NET 9 — insertion-order iteration in O(1) per add, but it does *not* support O(1) move-to-head, so you can't use it directly without workarounds.
2. **Single `SortedSet` keyed by access timestamp.** O(log n) per operation. Simpler but fails the O(1) constraint.
3. **Array + index-based circular buffer.** Works only for fixed-size "ring" caches where eviction is by insertion order, not access order — that's FIFO, not LRU.
4. **`ConcurrentDictionary` + per-entry timestamp, lazy eviction.** No linked list. `TryGet` updates timestamp. `Put` when full scans for the oldest. Wins on simplicity, loses O(1) on `Put` (becomes O(n) during eviction). Fine for small caches.

## Follow-up Questions

- How would you add a `TimeSpan` TTL? What's the tradeoff between lazy expiry (check at `TryGet`) and active expiry (background sweep)?
- Your thread-safe version wraps everything in one lock. How would you shard to reduce contention — and what's the failure mode of sharding an LRU?
- Prove that `LinkedList<T>.Remove(node)` is O(1). Where is that documented, and where would you look to confirm?
- Design an LRU that must survive process restarts. What changes? (Hint: linked list pointer invariants don't persist to disk.)
- Compare your design to `caffeine`'s W-TinyLFU. What workloads make TinyLFU strictly better than pure LRU?

## Common Mistakes

- Using `List<T>` instead of `LinkedList<T>` and reducing the problem to O(n) per access (move-to-front becomes a shift).
- Storing only keys in the list and looking up values in the dictionary on every access — works, but doubles lookups on the hot path.
- Forgetting that `TryGet` is a *write* from a concurrency standpoint. A `ReaderWriterLockSlim` gives no benefit here.
- Pre-sizing the dictionary to `capacity * 2` under the assumption that `Dictionary` hates fill factor. It doesn't — post-.NET Core 3, Dictionary handles near-capacity load fine.
- Throwing on `TryGet` for absent keys. The idiomatic C# `TryX` pattern returns `bool`; callers expect no exceptions on the miss path.
