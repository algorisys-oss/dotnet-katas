---
id: data/001-ef-change-tracking
title: "A bulk import starts at 5k rows/sec and slows to 50/sec by the millionth row. Why, and how do you fix it?"
topic: data
subtopic: ef-core
difficulty: senior
companies: [Microsoft, Amazon]
tags: [ef-core, change-tracking, bulk, asnotracking, batching]
estimated_minutes: 30
---

## Problem

```csharp
await using var db = new AppDb();
foreach (var row in csv.ReadAll())
{
    db.Orders.Add(new Order { ... });   // 1 million rows
}
await db.SaveChangesAsync();
```

The first 10k rows take 2 s. The last 10k take 200 s. Memory climbs to 4 GB.

1. What is EF Core doing that makes the 500,000th `Add` slower than the 10th?
2. Fix the throughput *without* dropping to raw ADO.NET. Explain what you gave up.
3. For a read-heavy endpoint returning 100k rows as JSON, what's the right combination of `AsNoTracking`, `AsSplitQuery`, and projection?
4. When is `AsNoTrackingWithIdentityResolution` the right answer, not `AsNoTracking`?

## Clarifying Questions

- Is this a one-shot import (pick a fast path, don't worry about elegance) or a recurring pipeline (operational concerns matter)?
- Can we use provider-specific bulk APIs (`SqlBulkCopy`, `COPY`)? EF abstraction may not be a hard requirement.
- Is there downstream logic per row (audit events, computed columns) or just raw inserts?

## Solution

```csharp
const int BatchSize = 1000;

await using var db = new AppDb();
db.ChangeTracker.AutoDetectChangesEnabled = false;

var buffer = new List<Order>(BatchSize);
foreach (var row in csv.ReadAll())
{
    buffer.Add(new Order { ... });
    if (buffer.Count == BatchSize)
    {
        db.Orders.AddRange(buffer);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();        // drop tracked entities, reset indexes
        buffer.Clear();
    }
}
if (buffer.Count > 0)
{
    db.Orders.AddRange(buffer);
    await db.SaveChangesAsync();
}
db.ChangeTracker.AutoDetectChangesEnabled = true;
```

Or the nuclear option: `SqlBulkCopy` / `Npgsql.BinaryImporter` — 10-100× faster, bypasses EF entirely, which is fine for a one-shot import.

## Walkthrough

EF Core's change tracker keeps an `EntityEntry` per tracked object, plus several internal indexes (entity-type map, state map, identity-resolution map). Two costs compound as the context grows.

**1. `DetectChanges` is O(n).** By default, every public operation that might persist (`SaveChanges`, `Find`, `ChangeTracker.Entries<T>()`) runs `DetectChanges` to compare each tracked entity's current values with its snapshot. At 500k tracked entities, one `Add` followed by an API call can scan half a million `EntityEntry`s — even though you only added one row.

**2. Identity resolution is a dictionary lookup per add.** EF maintains a `Dictionary<EntityKey, InternalEntityEntry>` keyed by primary key so `DbContext.Find(...)` is O(1) and duplicate inserts get caught. Adding to the dictionary is O(1), but it lives on the Large Object Heap once it gets big, and `Add`'s own logic walks the tracker anyway.

```text
foreach row:
  Add(entity)
    → traverse tracker entries (ChangeDetector may run under the hood)
    → create EntityEntry
    → index by primary key (dictionary grows)
    → attach navigation fixups (if any)
As tracker grows:
    - each Add gets slower (more work per entity, more GC pressure)
    - each SaveChanges runs DetectChanges over everything
    - memory balloons (snapshots + indexes + entity instances)
```

**Fix 1: disable auto-detect during the hot loop.** `AutoDetectChangesEnabled = false` skips the O(n) scan. Call `ChangeTracker.DetectChanges()` manually if/when needed. For inserts we don't need it — EF knows the entities are `Added`.

**Fix 2: batch and clear.** Every 1k rows, `SaveChangesAsync()` to drain the batch, then `ChangeTracker.Clear()` to release all the `EntityEntry`s. The context is now empty, back to fast `Add`s.

**Fix 3: `AsNoTracking` for reads.** For read-only queries, `AsNoTracking()` skips snapshotting and tracking. Responses materialise faster and don't carry change-tracking baggage. Default your read repository to `AsNoTracking()`; opt in to tracking when you intend to save.

**`AsNoTrackingWithIdentityResolution`.** `AsNoTracking()` loses identity resolution — the same DB row loaded twice becomes two CLR instances. For graph reads with `Include`, that can bloat memory and break equality assumptions in downstream code. The "with identity resolution" variant keeps a temporary identity map for the query lifetime only (not across queries), giving you one instance per key without full tracking.

**`AsSplitQuery`.** Orthogonal to tracking. It tells EF to issue one SQL statement per `Include`d collection, avoiding the Cartesian explosion of joins. Use for queries with multiple collection includes; measure first — split queries are multiple round-trips.

## Tradeoffs

- **Disabling `AutoDetectChanges`.** Saves the O(n) scan, at the cost of needing to reason about when changes are picked up. In a pure insert loop, fine. In any loop that mutates already-loaded entities, you must explicitly call `DetectChanges()` before `SaveChanges()`.
- **`ChangeTracker.Clear()` vs disposing + new context.** Clearing is cheap (no connection teardown). A fresh context each batch re-opens a connection; if you pool via `AddDbContextPool`, pooling covers most of the cost. `Clear()` is still simpler.
- **Batch size.** 500-5000 rows is the sweet spot on SQL Server and PostgreSQL. Too small: round-trip overhead dominates. Too large: insert commands exceed packet size or log buffer, start serialising to disk.
- **`SqlBulkCopy` / `COPY`.** Easily 10-100× EF for inserts. You lose `SaveChanges` lifecycle hooks, audit columns auto-populated by EF, and the single-transaction guarantee with surrounding EF writes (unless you enlist on `DbContext.Database.GetDbConnection()`). Worth it for ingestion pipelines; wrong for mixed workloads.

## Alternatives

1. **EFCore.BulkExtensions** / Z.EntityFramework.Extensions — third-party `BulkInsert`/`BulkUpdate`/`BulkMerge`. Works well, keeps EF-ish ergonomics, paid beyond a row threshold. Good middle ground.
2. **Staging table + MERGE.** Bulk-copy raw data into an unindexed staging table, then a single `MERGE INTO target ... FROM staging`. Keeps referential integrity, gives transactional upsert.
3. **`Batch` / `ExecuteUpdate`/`ExecuteDelete`** (EF Core 7+). For *updates and deletes* without loading entities — issues one SQL. Doesn't help inserts, but is the right answer for "set `processed = true` on 500k rows".
4. **Event-driven ingestion** (Kafka / EventBridge) with a downstream projection service rather than a synchronous import. Reframes the problem; out of scope here but often the real answer at scale.

## Follow-up Questions

- Show the SQL difference between `Where(x => x.Id == id).ExecuteUpdate(...)` and `Find(id); x.Status = ...; SaveChanges();`.
- Under what circumstances does `AutoDetectChangesEnabled = false` actually break your code? Give a concrete example.
- What's the cost difference in EF Core 8 between a tracked entity with 5 collection navs vs no navs? Where does the time go?
- How would you implement bulk-insert-then-emit-domain-events without losing either throughput or the events?
- Your colleague says "use `AsNoTracking` on every query, always". When is that wrong?

## Common Mistakes

- Calling `SaveChanges()` once at the end of a 1M-row loop and wondering why memory is 4 GB. The tracker owns every entity until `SaveChanges` completes.
- `ChangeTracker.Entries()` inside the hot loop to "see what's happening" — triggers `DetectChanges`, kills throughput.
- Using `AddRange` vs `Add` as if it were a bulk optimisation. Internally it's the same per-entity work; it only saves the method-call overhead, which is negligible.
- `AsNoTracking()` on a query that modifies entities. Changes won't be persisted — they're not tracked.
- Assuming `DbContext` is thread-safe because "I only use it from one method". Every `async`/`await` that races with another on the same context is a concurrency error; EF throws only sometimes.
