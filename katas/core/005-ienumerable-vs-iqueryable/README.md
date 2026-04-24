---
id: core/005-ienumerable-vs-iqueryable
title: "Why does this LINQ query fetch 1,000,000 rows from the database instead of 10?"
topic: core
subtopic: linq
difficulty: mid
companies: [Flipkart, Amazon, Microsoft]
tags: [linq, ienumerable, iqueryable, deferred-execution, ef-core]
estimated_minutes: 25
---

## Problem

The interviewer shows you two nearly-identical methods, both over a `DbSet<Product>` of 1M rows:

```csharp
public IEnumerable<Product> GetCheap_A(decimal max)
{
    IEnumerable<Product> q = _db.Products;
    return q.Where(p => p.Price <= max).Take(10);
}

public IEnumerable<Product> GetCheap_B(decimal max)
{
    IQueryable<Product> q = _db.Products;
    return q.Where(p => p.Price <= max).Take(10);
}
```

Questions:

1. Method A runs for 8 seconds and logs "reading 1,000,000 rows". Method B runs in 15 ms and fetches 10. What's the mechanical reason?
2. What SQL does each emit?
3. What happens if you `.ToList()` in the middle of either expression?
4. The intern changes `Where(p => p.Price <= max)` to `Where(p => IsPromoted(p))` where `IsPromoted` is a method that calls an external service. Now what happens with method B?

## Clarifying Questions

- What LINQ provider is in use? (EF Core vs Linq2DB vs a custom one — translation rules differ.)
- Are we awaiting (`ToListAsync()`) or materialising synchronously? (Doesn't change the semantics, only the threading story.)
- Is lazy loading on? (Relevant if the lambda touches navigation properties.)

## Solution

```csharp
public async Task<List<Product>> GetCheapAsync(decimal max, CancellationToken ct) =>
    await _db.Products
        .AsNoTracking()                      // not needed for a read-only projection but often wanted
        .Where(p => p.Price <= max)
        .OrderBy(p => p.Price)               // deterministic Take
        .Take(10)
        .ToListAsync(ct);
```

This stays in `IQueryable<Product>` through every operator, so the provider composes one SQL:

```sql
SELECT p."Id", p."Name", p."Price"
FROM "Products" p
WHERE p."Price" <= @p0
ORDER BY p."Price"
LIMIT 10;
```

## Walkthrough

`IEnumerable<T>` and `IQueryable<T>` look similar but route LINQ calls to entirely different implementations.

- **`IEnumerable<T>`** — LINQ to Objects. `Where`, `Select`, `Take` live in `System.Linq.Enumerable` and take a **`Func<T, bool>`**. The delegate is a real CIL method; the provider (LINQ to Objects is the "provider") iterates in-memory.
- **`IQueryable<T>`** — LINQ to Something-Else. `Where`, `Select`, `Take` live in `System.Linq.Queryable` and take an **`Expression<Func<T, bool>>`**. The expression tree is never compiled to IL at call time; it's handed to the provider (`IQueryProvider.CreateQuery<T>`) which translates it into SQL, a Mongo query, whatever.

```csharp
IEnumerable.Where(this IEnumerable<T> src, Func<T, bool> predicate)
IQueryable .Where(this IQueryable<T>  src, Expression<Func<T, bool>> predicate)
```

The **static type of the variable** determines which extension is resolved. In method A, we declare `IEnumerable<Product> q`, so even though `_db.Products` is an `IQueryable<Product>`, the extension `Enumerable.Where` is picked. The moment that extension runs, it iterates the source — which, for `DbSet<Product>`, means *materialising every row*. From that point on, the rest of the pipeline is in-memory.

```text
Method A (IEnumerable<Product>):
  _db.Products              IQueryable<Product>
  IEnumerable<Product> q  = _db.Products       ← widens to IEnumerable<T>
  q.Where(lambda)         → Enumerable.Where   (Func<T,bool>)
                          → under the hood:   foreach row in _db.Products yielding matches
                          → DbSet.GetEnumerator pulls ALL rows                     (BAD)
  .Take(10)               → Enumerable.Take    (filters the in-memory sequence)

Method B (IQueryable<Product>):
  IQueryable<Product> q   = _db.Products       ← stays IQueryable
  q.Where(lambda)         → Queryable.Where    (Expression<Func<T,bool>>)
                          → builds expression tree: Products.Where(p => p.Price <= max)
  .Take(10)               → Queryable.Take
                          → builds tree:      Products.Where(...).Take(10)
  ToList / iteration      → EF Core translates the WHOLE tree to SQL, runs it     (GOOD)
```

**Why the intern's `IsPromoted(p)` change breaks method B.** EF Core's expression visitor walks the tree and fails at `IsPromoted`: it's not a SQL-translatable method. Pre-EF Core 3.0 it silently fell back to client-side evaluation (pulling all rows and running the method in memory — stealthy O(n) disaster). EF Core 3.0+ throws `InvalidOperationException: The LINQ expression ... could not be translated`. Fix: split the query.

```csharp
var candidates = await _db.Products.Where(p => p.Price <= max).ToListAsync();
return candidates.Where(IsPromoted).Take(10).ToList();  // client-side past this point
```

**Deferred execution.** Both `Enumerable.Where` and `Queryable.Where` are lazy — they return a wrapper object. Execution happens when the sequence is enumerated (`foreach`, `ToList`, `First`, `Count`, `Aggregate`, etc.). That's also why method A is so slow: the `Where` / `Take` chain looks the same, but it enumerates a DbSet.

**`ToList` / `AsEnumerable` as a boundary.** Calling either materialises the query at that point and switches subsequent operators to LINQ-to-Objects. Useful when you need to apply a client-only method to a bounded result, but an accidental `.ToList()` mid-pipeline is the fastest way to turn method B into method A.

## Tradeoffs

- **Stay in `IQueryable<T>` as long as possible.** Every operator you express in the expression tree is one the database can push down (filter, sort, paginate, aggregate). The DB is better at all of them than your app.
- **`AsEnumerable()` is the explicit switch.** Reads better than `.ToList()` mid-pipeline and doesn't materialise — it just re-routes subsequent operators to `Enumerable`.
- **`IAsyncEnumerable<T>`** lives in a different layer; EF Core's `AsAsyncEnumerable` lets you stream results row-by-row across async boundaries. Use when the result set is unbounded.
- **Expression trees are not free.** Building them costs allocations and CPU on every query. For constant queries in a hot path, cache with `CompiledQuery` / `EF.CompileQuery<>`.

## Alternatives

1. **Type your variable as `var`.** Then the compiler infers `IQueryable<Product>`, and everything stays translatable. This is the most common real-world fix.
2. **Replace method A with raw SQL:** `_db.Products.FromSqlRaw("SELECT * FROM Products WHERE Price <= {0} LIMIT 10", max)`. Works, sacrifices type safety.
3. **Composite specification objects.** Encapsulate `IQueryable<T>` chains behind a `Specification<T>` that returns `IQueryable<T>`. Keeps widely-reused predicates type-safe and testable against in-memory collections for unit tests.
4. **`IQueryProvider` implementations you write yourself** — e.g., translating to a REST API or a GraphQL query. Rarely worth it; use a library.

## Follow-up Questions

- What type does `_db.Products.Where(...)` return? What about `_db.Products.ToList().Where(...)`?
- Why does `Enumerable.Where(source, predicate)` not implement `IQueryable.Where` by just compiling the expression to a delegate?
- Explain how `EF.CompileQuery<TContext, TResult>` avoids the per-call expression-build overhead.
- What's the behaviour of `Count()` on a million-row DbSet in method A vs method B? On the SQL side, what's emitted?
- Give a concrete case where `AsEnumerable` mid-pipeline is genuinely the right move.

## Common Mistakes

- Declaring a repository method as `public IEnumerable<Product> Search(...)` and returning a LINQ chain — callers can no longer compose new `Where` calls translatable to SQL.
- Using `FirstOrDefault(predicate)` on an `IEnumerable<Product>` wrapper of a DbSet — the method materialises everything before filtering.
- Assuming all methods translate. `DateTime.Now`, `Regex.IsMatch`, `MyStatic()` — none do. Check logs for translation warnings.
- Forgetting that `Take(n)` without `OrderBy` is non-deterministic across databases. Tests pass locally on SQLite, fail in prod on SQL Server.
- Logging `IQueryable<T>` in a debugger watch window — triggers `ToString()` which calls the provider and may emit a query. (EF Core prints the SQL text safely, but some providers don't.)
