---
id: "phase-03/002-deferred-execution"
title: "A LINQ Query Is a Recipe, Not a Result"
phase: 3
sequence: 2
difficulty: "intermediate"
tags: ["linq", "iterators", "deferred-execution"]
prerequisites: ["phase-03/001-choosing-a-collection"]
estimated_minutes: 13
---

## Concept

`Where`, `Select`, `Take`, `OrderBy` and friends do not compute anything. Each one
allocates a small **iterator object** that holds a reference to its source and your lambda.
Chaining four operators builds a four-deep linked structure and runs zero user code.

Work happens when something **enumerates**: a `foreach`, or a terminal operator like
`ToList`, `Count`, `First`, `Sum`, `Any`.

Enumeration is **pull-based**. The consumer calls `MoveNext` on the outermost iterator,
which calls `MoveNext` on its source, down to the original collection. One element travels
the whole chain before the next is fetched — there is no intermediate array between stages.

Two consequences follow, and they are opposite in sign:

- **Good:** `Where(...).First()` stops at the first match. Nine hundred thousand elements
  are never touched, and memory stays O(1).
- **Bad:** enumerating the query variable twice runs everything twice — including the
  database round trip, the file read, or the side effect.

## Key Insight

> The query variable holds the *description* of the work. Every enumeration executes that
> description again, from the beginning.

:::visual deferred-linq

## Experiment

```csharp
var calls = 0;

var numbers = Enumerable.Range(1, 20);
var query = numbers.Where(n => { calls++; return n % 7 == 0; })
                   .Select(n => n * 2);

Console.WriteLine($"after building the query, lambda calls = {calls}");

Console.WriteLine($"First() = {query.First()}");
Console.WriteLine($"after First(),           calls = {calls}");

Console.WriteLine($"Count() = {query.Count()}");
Console.WriteLine($"after Count(),           calls = {calls}");

var materialised = query.ToList();
var before = calls;
_ = materialised.Count;
_ = materialised.Count;
Console.WriteLine($"after 2x on the List,    calls = {calls} (unchanged from {before})");

// Closing over a mutable variable: the query reads it at ENUMERATION time.
var threshold = 5;
var late = numbers.Where(n => n > threshold);
threshold = 18;
Console.WriteLine($"late.Count() = {late.Count()}");
```

## Expected Output

```
after building the query, lambda calls = 0
First() = 14
after First(),           calls = 7
Count() = 2
after Count(),           calls = 27
after 2x on the List,    calls = 47 (unchanged from 47)
late.Count() = 2
```

Building the query ran the lambda zero times. `First()` ran it seven times and stopped.
`Count()` then re-ran the *entire* pipeline from the beginning — 7 + 20 = 27. `ToList()` was
a third full pass (27 + 20 = 47), but after it, reading `Count` twice off the `List<T>` costs
nothing at all. And `late` sees `threshold == 18`, not the `5` that was in scope when the
query was written — the lambda reads the variable when it runs, not when it was declared.

## Challenge

1. Replace `Where(...).First()` with `First(n => ...)`. Is the call count the same? What
   does that say about where short-circuiting lives?
2. Add `.OrderBy(n => n)` to the chain and re-run. `OrderBy` is deferred but **not
   streaming** — it must buffer everything before yielding the first element. Confirm from
   the call count.
3. Write an iterator method with `yield return` that prints on each yield. Call it, assign
   to a variable, and do not enumerate. Prove nothing printed.

## Deep Dive

`OrderBy` is the important exception to "one element at a time". So are `GroupBy`,
`Distinct`, `ToLookup`, `Reverse`, and `Join` on its inner sequence — all of them must
consume the entire source before producing anything, so they hold the whole sequence in
memory. Mixing a buffering operator into a pipeline over a million rows quietly turns an
O(1)-memory query into an O(n)-memory one.

The most expensive real version of the double-enumeration trap is `IQueryable`. There,
`Where` and `Select` build an **expression tree** which the provider translates to SQL, and
each enumeration is a separate round trip. The classic bug:

```csharp
var users = db.Users.Where(u => u.Active);     // no SQL yet
if (users.Any())                               // SELECT 1 ...
    foreach (var u in users) { }               // SELECT * ...  — a second query
```

And the classic disaster is enumerating a deferred query after the `DbContext` is disposed,
which throws `ObjectDisposedException` from a line that looks like a simple `foreach`.

The rule that covers all of it: **materialise at the boundary**. Call `ToList()` once, where
you know the data is needed, and pass the list onward. Return `IEnumerable<T>` from a method
only if you mean "this is lazy and I own the lifetime".

## Common Mistakes

- **Enumerating a query variable more than once.** Two `foreach` loops means two full passes.
- **Returning `IEnumerable<T>` backed by a live `DbContext` or an open file.** The caller
  enumerates later, and later is too late.
- **Assuming `Count()` is cheap.** On `IEnumerable<T>` it walks the whole sequence; on a
  `List<T>` the `Count` *property* is O(1). They are not the same member.
- **Capturing a loop variable in a query built inside a loop.** The lambda reads the
  variable when enumerated, not when created.
