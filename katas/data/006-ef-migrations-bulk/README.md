---
id: data/006-ef-migrations-bulk
title: "Update 10,000 rows in EF Core efficiently — and run a zero-downtime migration"
topic: data
subtopic: ef-core
difficulty: mid
companies: []
tags: [ef-core, bulk-update, executeupdateasync, migration, zero-downtime]
estimated_minutes: 25
---

## Problem

Two Junior/Mid interview asks merged into one kata:

1. **You need to update 10,000 records in a database using EF Core. How do you do it efficiently?**
2. **What are EF Core Migrations? How do you handle migrations in a production environment with zero downtime?**

Build:

- A "slow" approach (load → mutate → save) that round-trips per row.
- A "fast" approach using `ExecuteUpdateAsync` (.NET 7+) that translates to a single SQL `UPDATE`.
- A walk-through of the migration flow and the zero-downtime rules for breaking schema changes.

## Clarifying Questions

- Are we on EF Core 7+ (`ExecuteUpdateAsync` is built in) or earlier (need EFCore.BulkExtensions)?
- Is the table small (< 100k rows) or huge (millions)? Affects whether to do it in batches.
- Are there triggers / cascading updates we have to honour?
- For the migration: is the deploy a rolling update (multi-instance) or single-instance?

## Solution

### Bulk update — `ExecuteUpdateAsync` (one SQL statement)

```csharp
public static Task<int> FastBumpPriceAsync(ShopDb db, decimal increment, CancellationToken ct) =>
    db.Products.ExecuteUpdateAsync(
        sp => sp.SetProperty(p => p.Price, p => p.Price + increment),
        ct);

// Filtered:
public static Task<int> MarkCheapAsDiscontinuedAsync(ShopDb db, decimal threshold, CancellationToken ct) =>
    db.Products
        .Where(p => p.Price < threshold)
        .ExecuteUpdateAsync(
            sp => sp.SetProperty(p => p.Discontinued, true),
            ct);
```

### The slow approach (what NOT to do for 10k+ rows)

```csharp
var products = await db.Products.ToListAsync(ct);   // pulls every row over the wire
foreach (var p in products) p.Price += increment;   // change tracker marks each modified
await db.SaveChangesAsync(ct);                       // sends N UPDATE statements
```

## Walkthrough

### Why the slow path is slow

```text
SlowBumpPriceAsync sends:

   SELECT Id, Name, Price, Discontinued FROM Products       ─┐
   ─→ N entities materialised + tracked in memory            │  one round-trip,
                                                              │  but loads all data
   UPDATE Products SET Price = ... WHERE Id = 1              │
   UPDATE Products SET Price = ... WHERE Id = 2              │  N round-trips,
   UPDATE Products SET Price = ... WHERE Id = 3              │  one per row
   ...                                                        │
   UPDATE Products SET Price = ... WHERE Id = 10000          ─┘

Cost on a typical local DB:
   Load:    ~300 ms for 10k rows.
   Update:  ~10k × 1 ms each = ~10 seconds.
   GC:      10k tracked entities → noticeable working set.
```

### Why `ExecuteUpdateAsync` is fast

```csharp
db.Products.ExecuteUpdateAsync(sp => sp.SetProperty(p => p.Price, p => p.Price + increment));
```

translates to:

```sql
UPDATE Products SET Price = Price + @increment
```

One round-trip. No materialisation. No change tracker entries. The DB does all the work in one statement. Adds the `WHERE` clause from your LINQ `Where(...)` if present.

The kata's `Fast_path_does_not_load_entities_into_change_tracker` test asserts `db.ChangeTracker.Entries()` is empty after the call — proving no entities were materialised.

```text
FastBumpPriceAsync sends:

   UPDATE Products SET Price = Price + 5

10k rows updated in ~50 ms total. ~200× faster than the slow path.
```

### `ExecuteDeleteAsync` — same idea for deletes

```csharp
db.Products.Where(p => p.Discontinued).ExecuteDeleteAsync(ct);
```

`DELETE FROM Products WHERE Discontinued = 1` — one statement.

### Caveats

- **No change tracker means no `SaveChangesInterceptor` / shadow audit columns.** If your stack relies on auditing via `SaveChanges`, those don't fire.
- **No cascade/relationship handling beyond what the DB does.** EF won't fix up navigation properties.
- **Transactions are still respected** — wrap in `BeginTransactionAsync` if you need atomicity across multiple `ExecuteUpdate`s.
- **Returns the row count**, useful for logging and validation.

### When to batch instead

For *huge* tables (millions of rows), even a single `UPDATE` can lock the table for minutes. Batch it:

```csharp
const int batchSize = 5_000;
int updated;
do
{
    updated = await db.Products
        .Where(p => p.Price < threshold && !p.Discontinued)   // sentinel column
        .Take(batchSize)
        .ExecuteUpdateAsync(sp => sp.SetProperty(p => p.Discontinued, true), ct);
    await Task.Delay(100, ct);   // give the DB a breather
} while (updated > 0);
```

Each batch is short, releases locks, and lets other queries through.

### Migrations — what they are

Migrations are versioned schema changes. EF Core records each migration as a class that knows how to `Up` (apply) and `Down` (revert):

```bash
dotnet ef migrations add AddDiscontinuedColumn
dotnet ef database update
```

The `Up` method generates SQL like `ALTER TABLE Products ADD Discontinued bit NOT NULL DEFAULT 0`. EF Core stores the migration history in a `__EFMigrationsHistory` table.

### Zero-downtime migration — the rules

When you deploy a new app version that needs a schema change and you're running multiple instances, you cannot do "stop the world, migrate, start again". The rule:

> The schema must be compatible with **both** the old code and the new code at the same time.

This forces an **expand / contract** pattern across multiple deploys:

**Adding a column**:
1. **Expand**: `ALTER TABLE ADD NewCol NULL` — old code ignores it, new code writes it. Deploy schema first, then app.
2. **Backfill**: populate `NewCol` for existing rows (background job).
3. **Contract**: `ALTER TABLE ALTER COLUMN NewCol NOT NULL` — only after all rows have a value AND no old code is running.

**Renaming a column** (`OldName` → `NewName`):
1. Add `NewName`. Old code uses `OldName`; new code writes both.
2. Backfill `NewName` from `OldName`.
3. New code reads from `NewName`. Old code still uses `OldName`.
4. After old code retires, drop `OldName`.

**Removing a column**:
1. New code stops writing/reading the column. Schema unchanged.
2. After all old code retires, drop the column.

**Renaming a table** is the same expand/contract over the full table.

The breaking case is "rename + change semantics" (e.g., `Cents` was rupees, now paise). Avoid by using a *new* column with a new name and migrating data to it.

### Migration workflow in CI/CD

1. **Generate SQL script** from migrations: `dotnet ef migrations script`. Review by DBA.
2. **Apply schema first** (separate pipeline step, before deploying app).
3. **Deploy app** rolling — old + new instances coexist briefly. Both work because the schema is compatible.
4. **After rollout**, optionally contract (drop old columns, mark new ones NOT NULL).

Never run `dotnet ef database update` from inside the app at startup in production — race conditions when multiple instances start simultaneously, and it couples deploy timing.

## Tradeoffs

- **`ExecuteUpdateAsync` is dramatically faster** but skips the change tracker, audit interceptors, and entity-level validation.
- **Slow path is needed** when each row's update depends on per-row business logic that can't be expressed in SQL.
- **Batching protects the DB** from long-held locks but adds total elapsed time.
- **Zero-downtime migrations are mandatory for multi-instance prod** but require discipline — every PR with a schema change must follow expand/contract.
- **`Down` migrations rarely run in production**. Treat them as documentation for local development; deploy roll-back means restore from backup, not run `Down`.

## Alternatives

1. **`Microsoft.EntityFrameworkCore.Bulk` / EFCore.BulkExtensions** — pre-EF7 way to bulk update. Now superseded by `ExecuteUpdateAsync` / `ExecuteDeleteAsync`.
2. **Raw SQL via `ExecuteSqlRawAsync`** — when the SQL is too dynamic for LINQ. Pre-validate input to avoid SQL injection.
3. **Stored procedures** — pre-compiled, cached plan. Worth it for very hot paths or DBA-managed environments.
4. **Database trigger** — push the logic into the DB so the app doesn't need to do it. Maintenance burden.

## Follow-up Questions

- The slow path tracks 10k entities. What's the memory cost? When does it OOM?
- A migration adds a NOT NULL column with no default. Why does that fail on tables with rows?
- How do you migrate data while migrating schema, in one transaction? (Hint: usually you don't — separate them.)
- What's the difference between `ExecuteUpdateAsync` and stored procedures?
- A rolling deploy is at 50 % new code. The new code expects `NewCol` to be NOT NULL but the old code wrote rows with it NULL. How do you fix?

## Common Mistakes

- Using `ToListAsync()` to load 100k rows for a one-column update — should be `ExecuteUpdateAsync`.
- Running migrations from the app at startup — race in multi-instance, breaks rollback.
- Skipping the expand/contract dance for breaking schema changes — old instances crash mid-deploy.
- Adding NOT NULL columns without a default — migration fails when the table has rows.
- Dropping a column in the same release as removing the code that reads it — old instances crash.
- Using `ExecuteUpdateAsync` for per-row business logic — the `SetProperty(prop, p => fn(p))` only takes pure SQL-translatable expressions.
