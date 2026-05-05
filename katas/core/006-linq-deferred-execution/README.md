---
id: core/006-linq-deferred-execution
title: "Why does this LINQ query return different results when you enumerate it twice?"
topic: core
subtopic: linq
difficulty: mid
companies: []
tags: [linq, deferred-execution, closure, iteration]
estimated_minutes: 20
---

## Problem

A teammate ships this:

```csharp
var list = new List<int> { 1, 2 };
var query = list.Where(x => x % 2 == 0);

Console.WriteLine(query.Count());  // 1

list.Add(4);
list.Add(6);

Console.WriteLine(query.Count());  // 3 — surprised?
```

And later, this:

```csharp
for (int i = 0; i < 3; i++)
    thunks.Add(() => i);

Console.WriteLine(string.Join(",", thunks.Select(f => f())));  // 3,3,3
```

Explain what `Where`, `Select`, and friends actually return. Why does the first snippet re-evaluate? Why do the closures all return the same value? When does this become a production bug, and how do you defuse it?

## Clarifying Questions

- Is `source` an in-memory collection, an `IEnumerable<T>` from `yield return`, an `IQueryable<T>` over a database, or a stream?
- Does the consumer enumerate the result once or many times?
- Is the source mutable while the query is "alive"?
- Are we OK paying for an extra full materialisation, or is the source large/expensive?

## Solution

The mental model that resolves both surprises:

```csharp
public static class QueryEngine
{
    public static IEnumerable<int> EvensOver(IEnumerable<int> source, int threshold) =>
        source.Where(x => x % 2 == 0 && x > threshold);

    // Take a snapshot when you want a stable, multi-pass collection.
    public static IReadOnlyList<int> Materialize(IEnumerable<int> source) => source.ToList();
}
```

Rule of thumb: **assume every `IEnumerable<T>` re-runs from the beginning each time you enumerate it.** If that's wrong (one-shot generator) the code silently produces wrong answers. The only defence is an explicit `.ToList()` / `.ToArray()` at the boundary you control.

## Walkthrough

`Where(...)` does not run the predicate on anything. It returns a `WhereEnumerableIterator<T>` that *captures* the source reference and the predicate. That iterator only does work when something calls `GetEnumerator()` on it — which `Count()`, `foreach`, and `ToList()` all do.

```text
list.Where(p)
  ↓
new WhereListIterator<int>(list, p)         // zero work, just stores fields
  ↓
.Count()
  ↓
foreach (var x in this.source) yield ...    // runs predicate against current list state
```

Two consequences fall out of that:

1. **The query re-reads the source on every enumeration.** When the source is a `List<T>` or array, mutating the source between enumerations changes the result. This is the first snippet's "surprise".
2. **Iterator methods (`yield return`) re-enter top-down on every `GetEnumerator()` call.** That's usually safe but quietly expensive when the iterator owns a side-effecting resource:

```csharp
IEnumerable<string> ReadAllLines(string path)
{
    using var reader = File.OpenText(path);   // re-runs every enumeration
    string? line;
    while ((line = reader.ReadLine()) is not null)
        yield return line;
}

var lines = ReadAllLines("data.txt");
var n = lines.Count();        // opens file, reads to EOF, closes
var first = lines.First();    // opens file AGAIN, reads one line, closes
```

So `lines.Count() + lines.Count()` is not "double-counted" — it's "double-read", with two full file scans. The fix is `var snapshot = lines.ToList();` once at the boundary, then operate on `snapshot`.

The closure case is a separate trap that interacts with deferred execution badly:

```csharp
// Pre-C# 5 trap (still bites if you write a for-loop instead of foreach)
var thunks = new List<Func<int>>();
for (int i = 0; i < 3; i++)
    thunks.Add(() => i);   // ← captures the SAME i

thunks.Select(f => f()).ToList();  // [3, 3, 3] — all closures share one variable
```

Since C# 5, `foreach` declares a fresh loop variable per iteration, so closures inside `foreach` capture distinct values. `for` does not — so a `for`-loop combined with `Where`/`Select` capturing the index produces "all closures point at the final value".

```csharp
// Fix: take a copy
for (int i = 0; i < 3; i++)
{
    var local = i;            // new variable each iteration
    thunks.Add(() => local);
}
```

## Tradeoffs

- **Deferred execution is the default in LINQ-to-Objects** because it composes — a chain of `Where().Select().Where()` is one pass, not three passes with three intermediate lists. The cost is the surprise above when the source isn't stable.
- **`.ToList()` is the cheap fix** but doubles memory if the source is already in memory, and forces a full evaluation even when the consumer only needs the first item.
- **`.ToArray()` vs `.ToList()`**: `ToArray` has a trim-step (allocates exact-size, copies); `ToList` keeps a `T[]` buffer that may be 25-100% larger than needed. Use `ToArray` when the result is fixed-size and read-only; `ToList` when the consumer may add/remove.
- **`IQueryable<T>`** changes the rules entirely: the predicate is built into an expression tree, translated to SQL on enumeration. The same "every enumeration re-runs from the source" rule applies, but "the source" is the database round-trip — so re-enumerating an `IQueryable` runs the query again.

## Alternatives

1. **Eager evaluation by convention.** Some teams ban returning `IEnumerable<T>` from public APIs in favour of `IReadOnlyList<T>` or `IReadOnlyCollection<T>`. Pro: callers can't trip the deferred-execution trap. Con: API loses streaming ability for genuinely large/infinite sources.
2. **`IAsyncEnumerable<T>`** for I/O-backed streams. Same deferred semantics but the iteration is `await foreach` which makes the read side explicit. Required for EF Core 8+ async iteration.
3. **Materialise eagerly inside the producer.** If the data is small and the producer knows it, return `List<T>` from the producer rather than handing back an iterator. Trades memory for predictability.
4. **`IObservable<T>` (Rx)** flips the model: producer pushes, consumer subscribes. Removes the "enumerate twice" question entirely because there's no enumeration.

## Follow-up Questions

- How would the database-backed `IQueryable<T>` version of the same code behave? How many SQL round-trips does `query.Count() + query.Count()` make?
- Why does `var list = source.Where(p).ToList()` allocate two lists — the `WhereListIterator` and the result list — rather than one?
- When does `Where(...).Where(...)` collapse into a single iteration? Look at `WhereListIterator<T>.Where`.
- What's the difference between `IEnumerator<T>` and `IEnumerable<T>` and which one of those is "single-use"?
- What does `await foreach` actually compile to, and how does `IAsyncEnumerable<T>` differ from `Task<IEnumerable<T>>`?

## Common Mistakes

- Calling `.Count()` then `.Any()` then `.First()` on the same `IEnumerable<T>` and assuming it's one pass — three full enumerations.
- Returning `IEnumerable<T>` from a method that internally builds a list, then assuming the caller can enumerate cheaply forever. The caller may treat it as a stream and pay an unbounded cost.
- Using `for (int i = 0; ...)` and `Select(_ => i)` together. Captures one variable, all closures return the final value.
- `Logger.LogInformation(items.Count())` inside a hot path — silently materialises the entire stream just to log a count.
- Disposing the source while a deferred query is alive. Calling `GetEnumerator()` later re-enters the iterator method, hits `using var x = ...` on a disposed object, and throws.
