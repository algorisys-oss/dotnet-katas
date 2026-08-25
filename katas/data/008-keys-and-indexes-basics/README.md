---
id: data/008-keys-and-indexes-basics
title: "Primary key, foreign key, index: what they do and the write-cost trade-off"
topic: data
subtopic: sql
difficulty: junior
companies: []
tags: [sql, primary-key, foreign-key, index, ef-core, schema-design]
estimated_minutes: 18
---

## Problem

Beginner / Junior question:

> "What are a primary key, foreign key, and index? Can too many indexes hurt?"

Build a small `Customer + Order` schema with EF Core fluent configuration that demonstrates each concept. Then explain:

- What an index actually is, and why every PK has one for free.
- Why a foreign key prevents orphaned rows.
- Why adding too many indexes hurts write performance.
- When a composite (multi-column) index makes sense.

## Clarifying Questions

- Are we using EF Core fluent config or DataAnnotations?
- Is the table tiny (< 1000 rows) or large (millions)? Index value depends on size.
- Are reads more frequent than writes? Affects whether to add an index aggressively.
- Is the FK enforced by the DB (recommended) or only by application code?

## Solution

```csharp
public class Customer
{
    public int Id { get; set; }                       // PK by convention
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public List<Order> Orders { get; set; } = new();
}

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }                // FK
    public Customer Customer { get; set; } = null!;
    public DateTime OrderDate { get; set; }
    public decimal Total { get; set; }
}

protected override void OnModelCreating(ModelBuilder b)
{
    b.Entity<Customer>(c =>
    {
        c.HasKey(x => x.Id);
        c.HasIndex(x => x.Email).IsUnique();    // unique index → no duplicate emails
    });

    b.Entity<Order>(o =>
    {
        o.HasOne(x => x.Customer).WithMany(c => c.Orders)
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);    // delete orders when customer goes
        o.HasIndex(x => x.CustomerId);            // for join performance
        o.HasIndex(x => x.OrderDate);             // for date-range queries
    });
}
```

## Walkthrough

### Primary key: uniquely identifies a row

A primary key is a column (or composite of columns) where:

- Each row has a value.
- No two rows share the same value.
- The DB enforces both rules.

In .NET / EF Core, `int Id` is the convention; the DB auto-increments it on insert. The kata's `Primary_key_is_auto_assigned_on_insert` test verifies this.

Behind the scenes, every PK has an **index** automatically. SQL Server makes it a *clustered index* by default: the table is physically sorted by the PK. PostgreSQL / MySQL make it a regular B-tree index.

You can use natural keys (Email, ISBN) but most production schemas use surrogate keys (autoincrement int or `Guid`) because:

- Natural keys can change (someone updates their email).
- Joins on integer keys are faster than on long strings.
- Surrogates simplify migrations and replication.

### Foreign key: relationship enforced by the DB

A FK is a column that references another table's PK:

```csharp
public int CustomerId { get; set; }   // FK to Customer.Id
public Customer Customer { get; set; }
```

The DB enforces:

- You can't insert an Order with a CustomerId that doesn't exist (kata test `Foreign_key_to_missing_customer_is_rejected`).
- You can't delete a Customer if Orders point to it, unless you specify cascade.

**`DeleteBehavior.Cascade`**: deleting the parent deletes the children. Convenient but dangerous: easy to delete more than you meant. Alternatives:

- **Restrict / NoAction**: blocks the delete; force the application to clean up first.
- **SetNull**: nullifies the FK on children. Requires nullable FK column.
- **SetDefault**: sets to a specified default value.

For an ORM-level check on dangerous operations, EF Core can detect cycles in cascade chains and produces clearer errors than the DB.

### Index: what it actually is

An index is a sorted data structure (usually a B-tree) over one or more columns. The DB consults it to find rows by value efficiently.

```text
Without index:
  Find Customer where Email = "alex@example.com"
  → DB scans every row in Customer table.
  → O(N) work; ~1 ms per 1000 rows.

With index on Email:
  → DB walks the index B-tree.
  → O(log N) work; ~5 µs for any table size.
```

For 1M-row tables, the difference is 6 orders of magnitude. Indexes are **mandatory** on FK columns and any column used in WHERE clauses or JOIN conditions.

The PK has an index automatically. You add explicit indexes for everything else:

```csharp
o.HasIndex(x => x.CustomerId);      // join performance
o.HasIndex(x => x.OrderDate);       // date-range queries
```

### Why too many indexes hurt

Every index has a **write cost**: when you INSERT/UPDATE/DELETE a row, the DB must update every index on the affected columns.

```text
Table with 1 index (the PK):
  Insert row → 1 index update → fast.

Table with 8 indexes:
  Insert row → 8 index updates → 8× slower writes.
  Plus 8× the storage for index pages.
```

The trade-off:

- **Read-heavy** workloads (reporting, dashboards) benefit from many indexes.
- **Write-heavy** workloads (event ingest, audit logs) want minimal indexes, only what's truly needed.
- **Mixed** workloads need careful audit: every index should justify its write cost via measured query speed-up.

The rule of thumb: **don't add an index until a query is measurably slow**. Then audit the query plan, decide if an index is the right fix.

### Composite indexes: multi-column

For a query like `WHERE CustomerId = ? AND OrderDate > ?`:

```csharp
o.HasIndex(x => new { x.CustomerId, x.OrderDate });
```

A composite index on (CustomerId, OrderDate) seeks both predicates with a single B-tree walk. Two separate indexes on each column would force the DB to either pick one or do an index intersection, usually slower.

Order matters: a composite index on (A, B) helps queries with `WHERE A` or `WHERE A AND B` but **not** `WHERE B alone`. Pick the column with the most-selective filter first.

### Unique index: constraint via index

```csharp
c.HasIndex(x => x.Email).IsUnique();
```

Generates a unique index on Email. The DB rejects duplicate inserts with a `UNIQUE` constraint violation. The kata's `Unique_index_prevents_duplicate_emails` test verifies this.

Alternative: explicit unique constraint (`HasAlternateKey`). Same effect; subtly different metadata.

For business identity uniqueness (email, username, slug), use unique indexes: let the DB enforce. Don't rely on application-level "check then insert": racy under concurrency.

### Index cardinality: when an index is useless

An index on a column with very few distinct values (e.g., `IsActive: true/false`) doesn't help much. The DB might decide the index isn't worth using and falls back to a full table scan.

**High cardinality** (Email, OrderId, Timestamp): index helps.
**Low cardinality** (Status, Country, IsActive): index alone rarely helps; pair with a more selective column in a composite.

### Filtered indexes: index a subset

For the common query `WHERE Status = 'pending'` on a table where most rows are 'completed':

```sql
CREATE INDEX IX_PendingOrders ON Orders (Id) WHERE Status = 'pending'
```

Smaller, faster, focused on the hot subset. EF Core: `o.HasIndex(x => x.Id).HasFilter("Status = 'pending'")`.

Use sparingly: multiple filtered indexes on different subsets cost write performance, same as regular indexes.

### When NOT to index

- **Tables under ~1000 rows.** Full table scan is fast.
- **Columns rarely used in queries**.
- **Columns updated frequently.** Index churn dominates.
- **Wide tables already indexed adequately.** Diminishing returns.

### EF Core conventions vs explicit

EF Core auto-creates indexes on:

- All foreign key columns.
- Discriminator columns in TPH inheritance.

Everything else needs `.HasIndex(...)`.

For PK detection, EF Core uses the `Id` or `<EntityName>Id` convention. Override with `.HasKey(x => x.SomeOther)`.

### How to know your indexes are right

- **EXPLAIN / Query Plan**: run a slow query, look at the plan. Seeks via index = fast; full scan = slow.
- **DMVs (SQL Server)** like `sys.dm_db_missing_index_details` suggest indexes the optimiser would have used.
- **Index usage stats**: query the system catalogues to find indexes nothing uses; drop them.
- **Slow query log** (MySQL/Postgres): captures queries running over a threshold.

Audit indexes quarterly. Drop the unused ones; add only when queries demand it.

## Tradeoffs

Every index is a read subsidy paid for with write cost. The read side is dramatic: finding a customer by email drops from an O(N) scan, roughly a millisecond per thousand rows, to an O(log N) B-tree walk of about 5 µs at any table size. The write side is linear and easy to forget. A table carrying eight indexes updates eight B-trees on every insert, so writes run roughly eight times slower and the index pages cost storage of their own.

That ratio decides your index set, not intuition. A reporting table read constantly and written nightly can carry many indexes. An audit log or event-ingest table wants the primary key and almost nothing else. For anything mixed, the default is to add no index until a query is measurably slow, then read the plan and confirm an index is actually the fix.

Some of this is not a tradeoff. Every table needs a primary key. Any "must be unique" business rule belongs in a unique index rather than an application-level check-then-insert, which is racy the moment two requests arrive together. Foreign key columns need an index too, or joins and cascade checks fall back to scans.

Composite versus separate indexes is the choice people get wrong. For `WHERE CustomerId = ? AND OrderDate > ?`, one index on `(CustomerId, OrderDate)` seeks both predicates in a single walk, while two single-column indexes force the optimiser to pick one or intersect them. Column order is load-bearing: `(A, B)` serves `WHERE A` and `WHERE A AND B`, and does nothing for `WHERE B` alone. Selectivity decides the order, and it also decides whether an index is worth anything at all. `Email` has enough distinct values that a seek eliminates nearly every row; a boolean `IsActive` does not, and the optimiser will often ignore that index and scan. Low-cardinality columns earn their place only as the second column of a composite.

Cascade delete is the default worth arguing about. It makes orphan rows impossible with no application code, and it also means one `DELETE` against a customer silently removes their entire order history. `Restrict` forces the application to be explicit about what it destroys. Cascade for genuinely owned children, `Restrict` when the child rows have value of their own.

## Alternatives

1. **Natural keys** (Email, SSN): works but rigid.
2. **Composite primary keys** (`(CustomerId, OrderId)`): for inherently composite identities.
3. **Hash indexes** (Postgres): equality-only lookups; smaller than B-tree.
4. **Full-text indexes** for free-text search.
5. **Spatial indexes** for geographic queries.
6. **No FK enforcement** (use only application validation): common in heavy-write systems where the cost of FK checks dominates. Trade reliability for speed.

## Follow-up Questions

- Why does EF Core auto-create an index on every FK column?
- A query filters by `WHERE Email = ? AND CreatedAt > ?`: what's the best index?
- A table has 5 indexes; INSERT throughput dropped from 10k/sec to 2k/sec. Why?
- The DB engine decides whether to use an index per query. What does it look at? (Cardinality, statistics, query selectivity.)
- For a 100M-row table, would you ever do `OrderBy(x => x.Name)` without an index on `Name`?

## Common Mistakes

- **Forgetting FK indexes.** Joins scan tables.
- **Indexes on every column.** Write-perf collapse.
- **Cascade delete without thinking.** Accidentally removes more than intended.
- **Unique index missed.** The application checks for duplicates, then a race produces them.
- **Index by hope.** Adding indexes blind without checking the query plan.
- **Single-column indexes when composite would work better.** Query optimiser can't always combine them.
