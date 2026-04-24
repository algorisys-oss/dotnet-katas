---
id: data/004-dapper-vs-efcore
title: "When do you drop from EF Core to Dapper in the same codebase — and how do you not regret it in six months?"
topic: data
subtopic: orm
difficulty: mid
companies: [Zomato, Razorpay, Flipkart]
tags: [dapper, ef-core, orm, sql, reporting]
estimated_minutes: 20
---

## Problem

Your app uses EF Core for everything. A new reporting endpoint (`/dashboard`) joins 7 tables with 3 aggregations and returns 200 rows as JSON. EF Core emits a 900-line SQL with CTEs; the query plan is awful; the page times out.

1. What's Dapper actually doing differently from EF Core that makes it faster here?
2. Show how you'd introduce Dapper for this endpoint *without* your codebase growing two competing ORM layers.
3. The junior dev suggests "just use Dapper for everything". Argue both sides.
4. EF Core now has `FromSqlInterpolated` and `ExecuteSqlAsync`. Does Dapper still have a place?

## Clarifying Questions

- Is the dashboard read-only and idempotent? (If yes, Dapper is a clean fit.)
- Are there domain objects to materialise, or DTOs? (Dapper is best for flat DTOs.)
- What's the transaction story? (If this read sits inside a larger EF unit-of-work, Dapper needs to share the connection.)
- Do we have a way to version / review raw SQL? (Dapper loses the compile-time contract; you need migrations + tests.)

## Solution

Add Dapper alongside EF Core, share the connection and transaction, restrict Dapper to a `reads/` folder with flat DTOs:

```csharp
// DI
services.AddScoped<IReportQueries, ReportQueries>();

public interface IReportQueries
{
    Task<IReadOnlyList<DashboardRow>> GetDashboardAsync(int tenantId, CancellationToken ct);
}

public sealed class ReportQueries : IReportQueries
{
    private readonly AppDb _db;
    public ReportQueries(AppDb db) => _db = db;

    public async Task<IReadOnlyList<DashboardRow>> GetDashboardAsync(int tenantId, CancellationToken ct)
    {
        var conn = _db.Database.GetDbConnection();
        var rows = await conn.QueryAsync<DashboardRow>(
            DashboardSql.Query,
            new { TenantId = tenantId });
        return rows.ToList();
    }
}

public static class DashboardSql
{
    public const string Query = @"
        SELECT o.CustomerId, c.Name, COUNT(*) AS OrderCount, SUM(o.Total) AS Revenue
        FROM Orders o
        INNER JOIN Customers c ON c.Id = o.CustomerId
        WHERE o.TenantId = @TenantId
        GROUP BY o.CustomerId, c.Name
        HAVING SUM(o.Total) > 1000
        ORDER BY Revenue DESC
        LIMIT 200;";
}
```

`DashboardRow` is a `public sealed record(int CustomerId, string Name, int OrderCount, decimal Revenue);`.

## Walkthrough

**What EF Core does.** Given a LINQ query, EF builds an expression tree, runs it through a translation pipeline (identifier mapping, query compilation, SQL generation), emits a query with parameter placeholders, executes via ADO.NET, materialises each row into tracked entities with change-tracker snapshots, fixes up navigation references, returns.

For a complex aggregation across 7 tables, the translator often produces SQL that is semantically correct but optimiser-hostile: redundant subqueries, defensive `COALESCE`s, unnecessary joins to satisfy nullability. For reporting workloads, the shape EF *could* emit and the shape you *want* it to emit diverge.

**What Dapper does.** You write the SQL. Dapper runs it, returns rows, materialises each row into the target type by matching column names to properties. That's it.

```text
EF Core read path:
  LINQ → expression tree → translator → SQL
  ADO.NET → reader → entity materialiser → change-tracker snapshot → tracked entity

Dapper read path:
  your SQL →
  ADO.NET → reader → column-name to property mapper → plain object
```

No change tracker, no identity map, no lazy loading, no navigation fixup. 5-10× faster materialisation for flat result sets, and the SQL you shipped is what runs.

**Where EF still wins.**
- **Graph writes with invariants:** unit-of-work + change tracking catch orphaned entities, cascade deletes, and save the whole object graph in one `SaveChanges`.
- **Compile-time safety:** your LINQ fails to compile when the schema changes. Dapper's string SQL fails at runtime.
- **Migrations:** EF's migration tool owns the schema. Dapper is just a reader.
- **Testability with in-memory providers** (though SQLite is a better integration boundary than EF InMemory).

**Where Dapper wins.**
- **Known-shape read queries** with non-trivial SQL.
- **Stored procedures** — `QueryAsync<T>("sp_name", param, commandType: CommandType.StoredProcedure)`.
- **Tight perf budgets** — CRUD microservices with flat DTOs and sub-ms materialisation targets.
- **Complex result sets** (`QueryMultiple`) where one call returns 3 different row shapes.

**Sharing the connection.** `_db.Database.GetDbConnection()` returns EF's underlying `DbConnection`. Dapper queries over it join the same transaction if EF started one. If not, Dapper opens its own on each call. This is the key to avoiding "two ORMs fighting over connections" — they don't if you plumb Dapper through the EF connection.

**Repository pattern.** Don't let Dapper escape your data-access layer. Define `IReportQueries`, `IAnalyticsQueries`, etc. Controllers / handlers depend on the interface, not on Dapper directly. Swap the implementation if EF Core eventually translates the query well.

## Tradeoffs

- **Two ORMs means two mental models.** Engineers must know which to use and when. Mitigate with a naming convention: `*Queries` = Dapper reads, `*Repository` = EF writes. Enforce via analyzer or code review.
- **SQL as strings** rots silently. Add an integration test per query that hits a real DB shape (SQLite, test containers) and asserts row counts / columns.
- **Loss of change tracking** in reads is *the feature*. Don't reach for Dapper and then try to reimplement identity resolution.
- **Query plan portability.** Hand-written SQL is vendor-specific. `LIMIT` (PG/MySQL) vs `OFFSET/FETCH` (SQL Server) vs `TOP` vs none. Dapper doesn't translate; you own the dialect difference.

## Alternatives

1. **`FromSqlInterpolated<T>`** in EF Core — run raw SQL, return entities, fully tracked. Useful when you want to keep tracking but control the SQL. Loses Dapper's materialisation speed.
2. **`AsNoTracking().FromSqlInterpolated<T>`** for untracked raw SQL reads. Closer to Dapper in behaviour, still inside EF's pipeline.
3. **LINQ2DB** — another lightweight-mapper alternative with more LINQ support than Dapper. Middle ground.
4. **View + EF keyless entity.** Create a SQL view for the complex join, map a keyless entity (`[Keyless]` / `modelBuilder.Entity<T>().HasNoKey()`), query it via EF like any table. Keeps one ORM in the app; view is versioned in the migration.
5. **Generate the SQL, bypass both ORMs.** `DbCommand` + `IDataReader` with manual materialisation. Sometimes the right move; rarely worth the boilerplate.

## Follow-up Questions

- How does Dapper parameterise queries — by position or by name? What happens when the SQL references a parameter the dictionary doesn't have?
- Show how `QueryMultiple` maps a procedure that returns three result sets.
- You need to Dapper-read from inside an EF transaction. Write the code that participates in the transaction.
- Explain why `Dapper.Contrib` fell out of favour.
- With `ExecuteSqlInterpolated` and `ExecuteUpdate`, where does Dapper's relevance diminish? Where does it stay strong?

## Common Mistakes

- Using Dapper for writes and expecting navigation fix-up. Dapper writes what you tell it; it doesn't update related entities.
- Dapper queries without parameters — SQL injection risk returns.
- Opening a second connection inside an EF transaction because you didn't share `GetDbConnection()` — deadlocks, or silent second-transaction behaviour.
- Using Dapper's `dynamic` overloads "because DTOs are annoying". You lose all type safety and performance benefits.
- Mapping column names via aliases and then renaming a property; Dapper silently nulls the mismatched property. Pair with a "validate all columns bind" test harness.
