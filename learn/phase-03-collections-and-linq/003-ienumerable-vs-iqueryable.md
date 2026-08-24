---
id: "phase-03/003-ienumerable-vs-iqueryable"
title: "The Line Where LINQ Stops Being SQL"
phase: 3
sequence: 3
difficulty: "advanced"
tags: ["linq", "iqueryable", "expression-trees", "ef-core"]
prerequisites: ["phase-03/002-deferred-execution"]
estimated_minutes: 12
---

## Concept

`IEnumerable<T>` and `IQueryable<T>` support the same operator names and mean entirely
different things.

- `Enumerable.Where(this IEnumerable<T>, Func<T,bool>)` takes a **compiled delegate**. It
  runs in your process, on objects already in memory.
- `Queryable.Where(this IQueryable<T>, Expression<Func<T,bool>>)` takes an **expression
  tree** — data describing your lambda. The provider walks that tree and translates it to
  SQL.

Overload resolution picks between them purely on the **static type** of the source. So the
single most consequential thing in an EF query is where you write a cast, an
`AsEnumerable()`, or a `var` that happens to be typed `IEnumerable<T>`: everything after
that point stops being translated and starts running locally over whatever rows were
already fetched.

## Key Insight

> The moment the static type becomes `IEnumerable<T>`, the database stops filtering and your
> process starts. Everything after that line runs on rows you already paid to transfer.

## Experiment

```csharp
using System.Linq.Expressions;

// The compiler chooses based on the parameter type — same lambda, different meaning.
Func<int, bool>             compiled = n => n > 5;
Expression<Func<int, bool>> tree     = n => n > 5;

Console.WriteLine($"compiled: {compiled.GetType().Name}");
Console.WriteLine($"tree    : {tree.Body.NodeType} — {tree.Body}");
Console.WriteLine($"left    : {((BinaryExpression)tree.Body).Left.NodeType}");
Console.WriteLine($"right   : {((BinaryExpression)tree.Body).Right}");

// A tree can be inspected, rewritten, or translated. A delegate can only be invoked.
Console.WriteLine($"invoke tree: {tree.Compile()(9)}");

IQueryable<int> q = Enumerable.Range(1, 10).AsQueryable();
Console.WriteLine($"queryable Where -> {q.Where(n => n > 5).Expression.NodeType}");

IEnumerable<int> e = q;                       // the fateful widening
Console.WriteLine($"as IEnumerable, Where is now a delegate call");
Console.WriteLine(string.Join(",", e.Where(n => n > 5)));
```

## Expected Output

```
compiled: Func`2
tree    : GreaterThan — (n > 5)
left    : Parameter
right   : 5
invoke tree: True
queryable Where -> Call
as IEnumerable, Where is now a delegate call
6,7,8,9,10
```

The same source text produced either an opaque delegate or an inspectable tree, decided
solely by the target type.

## Challenge

1. In an EF Core project, write `db.Orders.Where(o => o.Total > 100).ToList()` and
   `db.Orders.ToList().Where(o => o.Total > 100)`. Turn on SQL logging and compare. How many
   rows crossed the wire in each?
2. Add `.Where(o => MyHelper(o))` where `MyHelper` is a local method. What exception does EF
   Core 3+ throw, and why is throwing better than the silent client-side evaluation older
   versions did?
3. Write an `ExpressionVisitor` that rewrites every `GreaterThan` into a `LessThan`. Apply it
   to `tree` and compile the result.

## Deep Dive

EF Core's shift in version 3.0 — from silently evaluating untranslatable predicates on the
client to throwing — is one of the most valuable breaking changes the framework has made.
The old behaviour turned `Where(o => o.Total > 100)` into "fetch the entire table, then
filter in memory" whenever the provider could not translate something, and it did so
without a warning. The symptom was a query that was fine in dev with 50 rows and took the
site down at 50 million.

The remaining trap is **`AsEnumerable()` used to make an error go away**. It works,
compiles, and moves the filter to the client. Use it deliberately and late — after the
`Where` clauses that must be translated, when you genuinely need in-memory-only logic such
as calling a local function on a small, already-filtered result set.

Projection is the other half. `Select(o => new OrderDto { ... })` translates to a narrower
`SELECT` list, so the database sends fewer columns. Projecting *after* materialisation
sends every column of every row first.

## Common Mistakes

- **`ToList()` before `Where`.** The most expensive character sequence in .NET data access.
- **Declaring the variable as `IEnumerable<T>` when it is a `DbSet`.** Overload resolution
  reads the declared type; `var` keeps it `IQueryable`.
- **`Count()` on an `IQueryable` inside a loop.** Each call is a round trip.
- **Assuming a translated `string` comparison matches C# semantics.** SQL collation decides
  case sensitivity, not `StringComparer`.
