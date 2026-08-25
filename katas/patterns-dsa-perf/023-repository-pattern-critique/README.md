---
id: patterns-dsa-perf/023-repository-pattern-critique
title: "Repository pattern over EF Core: when it's still useful and when it's an anti-pattern"
topic: patterns-dsa-perf
subtopic: design-patterns
difficulty: mid
companies: []
tags: [repository, ef-core, design-pattern, abstraction]
estimated_minutes: 18
---

## Problem

Mid/Senior question:

> "What is the Repository Pattern? Is it still relevant when using EF Core? Why or why not?"

Build two flavours:

1. **Generic Repository.** `IGenericRepository<T>` with `GetByIdAsync`, `GetAllAsync`, `AddAsync`, `SaveAsync`. The classic anti-pattern.
2. **Query Object.** `IOrderQueries` with intent-named methods (`RecentForCustomerAsync`, `TotalShippedRevenueAsync`). The pragmatic pattern.

Show how the generic one **degrades** EF Core's capabilities and the query-object one preserves them.

## Clarifying Questions

- Why does the team want a repository: testing, abstraction over DB, or DDD aggregates?
- Are queries simple `GetById`, or do they involve filters, joins, projections?
- Is the team using EF Core's `IQueryable` composition, or preferring explicit method names?
- Will the persistence layer ever change? Repositories rarely make swapping easier in practice.

## Solution

```csharp
// Generic repository: typically wrong over EF Core.
public interface IGenericRepository<T> where T : class
{
    Task<T?> GetByIdAsync(int id, CancellationToken ct);
    Task<IEnumerable<T>> GetAllAsync(CancellationToken ct);     // returns materialised list
    Task AddAsync(T entity, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}

// Query objects / specific methods named after intent: usually right.
public interface IOrderQueries
{
    Task<Order?> GetByIdAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<Order>> RecentForCustomerAsync(string customer, int limit, CancellationToken ct);
    Task<decimal> TotalShippedRevenueAsync(CancellationToken ct);
}
```

## Walkthrough

### What "Repository" originally meant

Per Eric Evans (DDD, 2004), a Repository is the **boundary between domain and persistence**. It exposes domain-shaped operations (`FindEligibleAccountForLoan`) and hides storage details. The motivation: keep domain logic free of persistence concerns.

That intent is still good. The mistake is implementing it as `IRepository<T>`: a generic CRUD shell that's too thin to be useful.

### Why a generic repository over EF Core is harmful

**Problem 1: It's a layer that adds nothing.** `DbSet<T>` already implements:
- `FindAsync(id)`: get by primary key.
- `Add(entity)`: track for insert.
- `Where(...).ToListAsync()`: query and materialise.

Wrapping these in `IGenericRepository<T>` just renames them. No new capability, no new safety.

**Problem 2: It hides the queryable.** Once you return `IEnumerable<T>`, the caller can no longer compose:

```csharp
// With repo:
var all = await repo.GetAllAsync(ct);            // pulls EVERY row from DB
var recent = all.Where(o => o.Customer == "alex").Take(10);   // filters in memory

// With DbSet:
var recent = await _db.Orders
    .Where(o => o.Customer == "alex")             // filter in SQL
    .Take(10)
    .ToListAsync(ct);
```

The repo version sends `SELECT * FROM Orders` (potentially millions of rows). The direct version sends `SELECT TOP 10 ... WHERE Customer = 'alex'`. Same code shape, two orders of magnitude difference.

**Problem 3: It blocks EF Core features.** Once everything goes through `IGenericRepository<T>.GetAllAsync`, you can't easily use:

- `Include` / `ThenInclude` for eager loading specific navigations.
- `Select` projections to pull only the columns you need.
- `AsNoTracking` for read-only queries.
- `AsSplitQuery` for cartesian-explosion fixes.
- Raw SQL escape hatches.

You'd add a method per use case (`GetWithIncludes`, `GetProjected`, ...) until your "generic" interface is dozens of methods. The abstraction has decayed.

**Problem 4: It hurts testing more than it helps.** People say "repository makes it easy to mock". But:

- `Mock<IGenericRepository<Order>>` setups are verbose. Each test arranges 5 method calls.
- The tests verify your **mock's** behaviour, not the database's.
- EF Core's **InMemoryProvider** or SQLite in-memory gives real LINQ semantics without mocking.

For unit tests of business logic, prefer SQLite-backed `DbContext` directly. For controller tests, `WebApplicationFactory` with a test DB.

**Problem 5: It misleads about pluggability.** "We could swap EF for Dapper if we keep things behind a repo." In reality:

- The shapes that work in EF (`IQueryable`, lazy loading, navigation properties) don't translate to Dapper.
- Real swaps require rewriting query logic, not just plugging in a new implementation.

The repository is the dual of "premature optimisation": premature abstraction.

### When a Repository IS still right

- **Aggregate boundaries (DDD).** When domain logic operates on aggregates with invariants, a per-aggregate repository (`IOrderRepository.GetByIdWithItems`) keeps consistency at the boundary. Note: this is **per-aggregate**, not generic.

- **CQRS / read-side abstraction.** Separate read store (Redis, Elastic) from write store (SQL). The read repository hides the projection.

- **Multi-source data access.** Some entities live in SQL, others in an external API. A repository unifies access.

- **Tests that need a real DB but the DB is heavyweight.** Wrap the EF context in a thin per-aggregate interface; mock only that interface for fast tests.

The query-object approach (named methods that return materialised data) is essentially "specific repository per use case" without the generic pretence. That's the production-friendly version.

### Comparison on a real query

```csharp
// Generic repo:
var orders = await repo.GetAllAsync(ct);
var total = orders.Where(o => o.Shipped).Sum(o => o.Total);

// SQL:  SELECT * FROM Orders                  ← all rows, all columns
// Then:                                        ← .NET sums them in memory

// Query object:
var total = await queries.TotalShippedRevenueAsync(ct);

// SQL:  SELECT SUM(Total) FROM Orders WHERE Shipped = 1   ← one row, one column
```

For 100k orders, the first version pulls ~10 MB of data and does a managed-side sum. The second pulls 8 bytes. Same result; 1000× faster.

### When to expose IQueryable from a query object

Sometimes you want the caller to compose further (paging, sorting). A reasonable pattern:

```csharp
public IQueryable<Order> AllOrders() => _db.Orders.AsQueryable();
// caller: .Where(...).Skip(...).Take(...).ToListAsync()
```

This leaks EF Core into the caller: that's by design. The caller is *usually* the same team writing the repository; the abstraction wasn't earning its keep.

For boundaries between teams or between domain and infrastructure, materialise on the way out.

### Unit-of-Work: separate question, often conflated

`SaveChangesAsync` already implements Unit-of-Work in EF Core. Wrapping it in `IUnitOfWork` is the same anti-pattern as wrapping `DbSet`. Use `DbContext.SaveChangesAsync` directly; don't add a `Commit` method that just forwards to it.

If you genuinely have multiple `DbContext`s and need to coordinate, use `TransactionScope` or an explicit transaction handle, not a homegrown UoW interface.

## Tradeoffs

The generic repository's cost is measurable, which is what lifts this above a taste argument. `GetAllAsync` returns `IEnumerable<T>`, so any filter the caller applies runs in memory after `SELECT * FROM Orders` has already crossed the wire. Across 100k orders the query-object version issues `SELECT SUM(Total) FROM Orders WHERE Shipped = 1` and transfers 8 bytes where the generic version transfers about 10 MB. The abstraction did not hide the database. It hid the fact that you were using it badly.

Losing the queryable loses the rest of EF Core with it: `Include`, `Select` projections, `AsNoTracking`, `AsSplitQuery`, raw SQL escape hatches. Each one you need comes back as another method on the interface, and a "generic" repository carrying thirty methods has already told you the abstraction never fit.

The testing argument deserves dismantling, because it is why most teams adopt this. Mocking `IGenericRepository<Order>` produces tests that confirm your mock behaves the way you configured it, which is not a fact about your system. SQLite in-memory gives real LINQ translation, real constraint violations, and real query semantics for a few milliseconds per test. The pluggability argument fails the same way: swapping EF for Dapper means rewriting every query, because `IQueryable` composition and navigation properties have no Dapper equivalent, and the interface you preserved does not survive the change.

The version that works is the same idea minus the generics. A query object with intent-named methods is a per-use-case repository. It materialises on the way out, names what the caller actually wanted, and keeps EF composition on the inside where it can use everything. DDD's per-aggregate repository is that shape again, small and domain-named, and it is what Evans described in the first place.

Two exceptions are real. A read side backed by a different store than the write side needs something to hide the projection, and entities split across SQL and an external API need something to unify them. Both are specific interfaces for specific reasons, not `IRepository<T>`. `IUnitOfWork` over `SaveChangesAsync` is the same mistake one floor up: `DbContext` already is the unit of work, and a `Commit()` that forwards to `SaveChangesAsync` has contributed a name and nothing else.

## Alternatives

1. **CQRS handlers.** Each query/command is its own class. No repository at all; handlers use `DbContext` directly. Tidy in larger codebases (MediatR popularised this).
2. **Specification pattern.** Encode queries as objects (`new RecentOrdersForCustomer("alex").Apply(query)`). Useful when many queries share filters; over-engineered for simple cases.
3. **Direct ADO.NET / Dapper.** When EF's overhead matters and you want raw SQL. Different abstraction; no repository in the way.
4. **GraphQL HotChocolate** with `IQueryable` projection: the API layer composes queries; no repository in between.

## Follow-up Questions

- A team wants to "abstract the database" with `IRepository<T>`. What questions do you ask before agreeing?
- The same query needs to run with and without `AsNoTracking`. How do you express that in a query object?
- For a join across `Order` and `Customer`, does each go in a separate repository or the `OrderQueries`?
- Why does `_db.Orders.FindAsync(id)` sometimes return immediately without hitting the DB?
- The team has 50 `IOrderQueries` methods. When does it make sense to break them up?

## Common Mistakes

- `IRepository<T>` with `GetAll` returning `IEnumerable<T>`: silently full-table-scans.
- Wrapping `_db.Orders` so callers can't use `Include`, `Select`, `AsNoTracking`: features lost.
- `IUnitOfWork.Commit()` over `SaveChangesAsync()`: useless layer.
- Mocking `IRepository<T>` in tests instead of using SQLite in-memory: tests verify mocks, not behaviour.
- "Future-proofing" the repository for a DB swap that never happens.
- One generic repository plus dozens of overloads: the abstraction decayed; admit it and switch to query objects.
