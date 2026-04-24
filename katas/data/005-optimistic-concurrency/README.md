---
id: data/005-optimistic-concurrency
title: "Two users open the same record, both edit, both save. How do you make the second save fail — correctly?"
topic: data
subtopic: concurrency
difficulty: senior
companies: [Microsoft, Razorpay]
tags: [optimistic-concurrency, rowversion, ef-core, retry]
estimated_minutes: 30
---

## Problem

A classic lost-update scenario:

```
t=0  Alice and Bob both GET /products/42    → both see { Price: 100, Stock: 50 }
t=1  Alice PATCH /products/42  { Price: 90 }
t=2  Bob  PATCH /products/42  { Stock: 45 }    (did not know Alice lowered price)
t=3  Result: Price: 100 (Bob overwrote Alice's update), Stock: 45
```

1. What's the mechanism to make Bob's save fail *or* merge safely?
2. Implement it in EF Core. Handle the exception well — what does "well" mean here?
3. How do you expose this to an HTTP client so the client can decide to merge or re-prompt?
4. When is optimistic wrong — i.e. when should you go pessimistic (`SELECT ... FOR UPDATE`)?

## Clarifying Questions

- What's the expected conflict rate? Optimistic is great for low-conflict (<5%); thrashes above that.
- Are edits atomic (one field per request) or broad (full DTO)? Atomic shrinks the conflict surface.
- Do we have an idempotency requirement? (PUT repeated after success should be a no-op.)
- Can we retry server-side on conflict, or must the client decide?

## Solution

Add a `RowVersion` shadow property that the database maintains automatically, map it as a concurrency token, and handle `DbUpdateConcurrencyException`:

```csharp
public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

// DbContext:
modelBuilder.Entity<Product>()
    .Property(p => p.RowVersion)
    .IsRowVersion();
```

The PATCH handler:

```csharp
public async Task<IResult> Patch(int id, PatchProductDto dto, AppDb db, CancellationToken ct)
{
    var product = await db.Products.FindAsync(new object?[] { id }, ct);
    if (product is null) return TypedResults.NotFound();

    if (!RowVersionsEqual(product.RowVersion, dto.RowVersion))
        return TypedResults.Conflict("Stale; refetch.");

    if (dto.Price.HasValue) product.Price = dto.Price.Value;
    if (dto.Stock.HasValue) product.Stock = dto.Stock.Value;

    try
    {
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new { product.RowVersion });
    }
    catch (DbUpdateConcurrencyException)
    {
        return TypedResults.Conflict("Concurrent update; refetch.");
    }
}
```

Expose the `RowVersion` (base64-encoded) in the GET response; the client sends it back in `If-Match` header (`ETag`) or in the payload. Server treats a mismatch as `412 Precondition Failed` or `409 Conflict`.

## Walkthrough

Optimistic concurrency relies on: every update statement carries a predicate that the row hasn't changed since read. If zero rows update, someone got there first.

EF Core, with `IsRowVersion()`, emits:

```sql
UPDATE Products
SET Price = @new_price, Stock = @new_stock
WHERE Id = @id AND RowVersion = @old_row_version;
```

`RowVersion` is an 8-byte column maintained by SQL Server (`rowversion` type), PG (use `xmin` system column or an `int` manually bumped in a trigger), or MySQL (no native type, use a version column bumped in a BEFORE UPDATE trigger). EF's concurrency token machinery is portable; the column mechanism is vendor-specific.

```text
Alice's UPDATE:
  WHERE Id=42 AND RowVersion=0x00000001
  1 row affected → SaveChanges succeeds
  RowVersion is now 0x00000002

Bob's UPDATE (still holds RowVersion=0x00000001):
  WHERE Id=42 AND RowVersion=0x00000001
  0 rows affected
  EF sees the zero count, throws DbUpdateConcurrencyException
```

**Handling the exception well** means at minimum:

1. Return a structured error the client can act on (409 with body that says "refetch and resubmit").
2. Preserve the user's edit so they don't have to type again.
3. Ideally: offer a three-way merge (their change, your change, server state) for UX-friendly apps.

**ETag + If-Match.** The HTTP-native way:

```
Server: GET /products/42  → 200 OK, ETag: "AAAAAAAAA7k="
Client: PATCH /products/42  If-Match: "AAAAAAAAA7k="  body: { Price: 90 }
Server (if match): 200 OK,  ETag: "AAAAAAAAA9k="
Server (if stale): 412 Precondition Failed
```

This is cleaner than sticking `RowVersion` in the body — it's standardised, cacheable, and tools like CDNs respect it.

**Retry logic.** Server-side retry is appropriate when the "collision" is a clock race, not a semantic one. For a stock decrement (`stock -= 1`), loading fresh and retrying is correct. For a name change, retrying blindly would overwrite. Rule: retry if your change commutes with other changes; never retry if it doesn't.

```csharp
for (var attempt = 0; attempt < 3; attempt++)
{
    try { await db.SaveChangesAsync(ct); return; }
    catch (DbUpdateConcurrencyException ex)
    {
        var entry = ex.Entries.Single();
        await entry.ReloadAsync(ct);         // bring fresh values into the local entity
        // re-apply your mutation on the fresh state; typical for commutative changes
    }
}
```

## Tradeoffs

- **Optimistic** scales well when conflicts are rare. No locks, no waiting, no lock escalation. Fails under heavy contention because everyone retries, wasting work.
- **Pessimistic** (`SELECT ... FOR UPDATE`) scales poorly but gives you mutex-like guarantees. Use when conflict is the norm (seat booking, inventory decrement). See `data/003-transactions-isolation-levels`.
- **`RowVersion` byte array** adds 8 bytes per row. Negligible; nothing to worry about.
- **ETag vs embedded token.** ETag is more HTTP-idiomatic but requires HTTP-layer discipline (if a proxy strips `If-Match`, you lose concurrency). Embedded token is foolproof but ties client schema to server schema.

## Alternatives

1. **Per-field versioning.** Track last-updated-by per field (vector clock). Merge field-by-field. Complex; used in collaborative docs (Google Docs OT), not REST CRUD.
2. **Event sourcing.** No "update" at all — append events. Conflict becomes event ordering / projection logic, not an exception at write time.
3. **Idempotency keys.** Client sends `Idempotency-Key` header; server detects duplicate and returns cached response. Orthogonal to concurrency; covers the "retry the same request" case, not the "concurrent distinct updates" case.
4. **CRDTs.** Conflict-free by construction for specific data types (counters, sets). Extreme for a typical CRUD app; essential for offline-first distributed systems.

## Follow-up Questions

- Walk through the SQL that EF emits for an update when `RowVersion` is configured on SQL Server vs PostgreSQL.
- Explain why `DbUpdateConcurrencyException` is sometimes thrown for a non-concurrency reason (e.g., the row was deleted). How do you disambiguate?
- How would you expose optimistic concurrency for a hierarchical aggregate (Invoice with LineItems)?
- Under what conditions does `ReloadAsync` + retry *appear* to work but actually lose updates?
- In a microservices world, service A owns a record and service B wants to propose an update. Sketch the concurrency control across a service boundary.

## Common Mistakes

- Handling `DbUpdateConcurrencyException` by calling `SaveChanges()` again *without* reloading. Same stale token; same failure.
- Using a `DateTime LastModified` as the concurrency token. Clock skew, granularity, resolution issues. Use `byte[] RowVersion` or an `int Version` bumped in a trigger.
- Returning 500 on concurrency conflict. It's a 409 or 412 — the request was well-formed, the state disagreed.
- Retrying 5 times in the handler with no jitter. Stampeding herd when the underlying issue is contention, not a transient blip.
- Silent "last-write-wins" UI that swallows the conflict. Users lose edits without knowing.
