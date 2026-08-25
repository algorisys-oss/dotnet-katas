---
id: web-api/017-pagination-sorting-filtering
title: "Pagination, sorting, filtering: offset vs cursor and the cap-the-pagesize rule"
topic: web-api
subtopic: api-design
difficulty: mid
companies: []
tags: [pagination, sorting, filtering, offset, cursor, api-design]
estimated_minutes: 22
---

## Problem

Junior / Mid interview question:

> "How would you add pagination, sorting, and filtering to a list endpoint without making it messy?"

Build two list endpoints over a `CustomerStore`:

1. **Offset-based** (`GET /customers?page=2&pageSize=20&sort=name&desc=true&name=alex`): for typical "page X of Y" UIs.
2. **Cursor-based** (`GET /customers/cursor?after=42&pageSize=20`): for infinite scroll and large or fast-changing datasets.

Then explain when to pick which, and the production-grade rules (cap the page size, stable sort, validate inputs).

## Clarifying Questions

- Is this UI-driven ("show page 5 of 20") or API-driven ("walk through all 1M records")? Affects offset vs cursor.
- Will the data change while the user paginates? Cursors handle this better.
- Are there many filter / sort combinations? Affects whether to expose them all or pick a few.
- What's the largest sane page size? Hard cap matters for protection.

## Solution

```csharp
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page, int PageSize, int TotalCount, int TotalPages);

public static PagedResult<Customer> ListOffset(
    CustomerStore store, int page, int pageSize, string? nameContains, string sort, bool descending)
{
    if (page < 1) page = 1;
    if (pageSize < 1) pageSize = 20;
    if (pageSize > 100) pageSize = 100;       // hard cap

    var query = store.All.AsEnumerable();

    if (!string.IsNullOrWhiteSpace(nameContains))
        query = query.Where(c => c.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase));

    // Stable ordering: always include Id as a tie-breaker.
    query = sort.ToLowerInvariant() switch
    {
        "name" => descending ? query.OrderByDescending(c => c.Name).ThenBy(c => c.Id)
                              : query.OrderBy(c => c.Name).ThenBy(c => c.Id),
        // ...
        _ => descending ? query.OrderByDescending(c => c.Id) : query.OrderBy(c => c.Id),
    };

    var materialised = query.ToList();
    var items = materialised.Skip((page - 1) * pageSize).Take(pageSize).ToList();
    return new PagedResult<Customer>(items, page, pageSize, materialised.Count,
        (int)Math.Ceiling(materialised.Count / (double)pageSize));
}
```

## Walkthrough

### Offset pagination: the everyday default

```http
GET /customers?page=2&pageSize=20
```

Maps to:

```sql
SELECT ... FROM Customers ORDER BY Id LIMIT 20 OFFSET 20
```

The simplest mental model: page 1 is rows 1-20, page 2 is rows 21-40. Returns page metadata (total count, total pages) so the UI can render "Page 2 of 5" navigation.

✅ **Easy for users**: jumps to page 47 directly.
✅ **Total count** lets the UI show "of N".

❌ **Slow on deep pages**: `OFFSET 100000` makes the DB read and discard 100k rows.
❌ **Inconsistent under writes**: if a row is inserted while the user paginates, it can shift everything down; they see the same row twice or skip one.
❌ **Total count is expensive**: full count over a filtered query.

Best for: UIs with reasonable page depth (< 100 pages) and stable data.

### Cursor pagination: the production heavyweight

```http
GET /customers/cursor?after=42&pageSize=20
```

Maps to:

```sql
SELECT ... FROM Customers WHERE Id > 42 ORDER BY Id LIMIT 20
```

Returns the items plus a `NextCursor` field (the last item's Id). The next request uses that cursor to fetch the next page.

✅ **Constant time regardless of depth**: no `OFFSET 100000` scan.
✅ **Stable under writes**: new items don't affect already-paginated cursors.
✅ **No total count needed**: scrolls until exhausted.

❌ **Can't jump to "page 47"**: only sequential.
❌ **Slightly more complex on the client.** Must remember the cursor.

Best for: infinite scroll, mobile feeds, exporting large datasets, anything where data changes mid-iteration.

### Why `Id` as cursor (and the strict-greater-than)

The kata uses `Id > cursor` as the predicate, ordered by `Id ASC`. This:

- Returns items strictly **after** the cursor (no overlap with the previous page).
- Works because Ids are monotonically increasing and unique.

For composite ordering (e.g., sorted by `JoinedAt`), the cursor must encode both fields:

```http
GET /customers/cursor?afterDate=2024-05-01&afterId=42
```

The predicate becomes `(JoinedAt, Id) > (afterDate, afterId)`: lexicographic. Some teams encode the cursor as base64-encoded JSON to keep clients agnostic.

### Cap the page size: defense against abuse

```csharp
if (pageSize > 100) pageSize = 100;
```

Without a cap, a malicious or buggy client requests `pageSize=1000000` and exhausts memory. **Always cap**. Common values: 100 for regular APIs, 1000 for batch / export endpoints.

A typical mistake: validate the cap server-side but accept the client's request as-is when smaller. That's correct. Don't let the cap silently slip: return 400 if the client requests over-cap (or just clamp and return what you can; document the convention).

### Stable sort: the tie-breaker rule

If you sort by `Name`:

```sql
ORDER BY Name ASC LIMIT 20 OFFSET 20
```

…and two customers have `Name = "Alex"`, the DB might return them in any order. Across pages, the same row could appear or vanish.

**Always add the PK as a final tie-breaker**:

```sql
ORDER BY Name ASC, Id ASC LIMIT 20 OFFSET 20
```

The kata's `OrderBy(c => c.Name).ThenBy(c => c.Id)` does this. Same for `JoinedAt`: if two customers joined in the same instant, `Id` decides.

### Filtering: explicit query parameters

```csharp
?name=alex&minTotal=100
```

Each filter becomes a `WHERE` clause if non-null. Avoid magic operators in URLs; explicit names beat clever query DSLs (`?filter=name:alex,total>100`) because:

- Explicit params are self-documenting.
- Validation is per-param.
- OpenAPI describes them cleanly.

For complex filters, accept a `POST /customers/search` with a JSON body. Don't smuggle complex filters through GET URL parameters.

### Sort direction: the `desc` parameter

```csharp
?sort=name&desc=true
```

vs the alternative `?sort=-name` (Stripe-style):

```csharp
?sort=-name
```

Both work. The kata uses an explicit boolean for clarity. Either is fine; pick a project convention and stick to it.

### Returning total count: when to skip it

For offset pagination, total count is the natural metadata:

```json
{ "items": [...], "page": 2, "pageSize": 20, "totalCount": 487, "totalPages": 25 }
```

But computing total count costs a full filtered count query. For very large tables, this can dominate response time. Options:

- **Approximate count**: use `EXPLAIN` plan estimates instead of `COUNT(*)`. Postgres has `pg_class.reltuples`.
- **Skip total**: return `{ hasMore: bool }` instead. UI renders "Next" button without showing total.
- **Cache total**: invalidate periodically, accept staleness for UX.

For 100M-row tables, omit total count. The UX of "Page 1 of ~10M" is meaningless anyway.

### EF Core implementation notes

```csharp
var query = _db.Customers.AsQueryable();

if (!string.IsNullOrWhiteSpace(name))
    query = query.Where(c => c.Name.Contains(name));

query = (sort, desc) switch
{
    ("name", false) => query.OrderBy(c => c.Name).ThenBy(c => c.Id),
    // ...
};

var totalCount = await query.CountAsync(ct);
var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
```

Two queries: one for count, one for items. With proper indexes on the sort column + Id, this stays fast through a few thousand pages.

### Cursor with EF Core: `SkipWhile`-equivalent

For cursor pagination on a DB:

```csharp
var query = _db.Customers
    .Where(c => afterId == null || c.Id > afterId)
    .OrderBy(c => c.Id)
    .Take(pageSize + 1);    // +1 to detect "has more"
```

Same pattern as the kata's in-memory version. Indexed on `Id`, this is O(log N) per page.

### Search / full-text: different beast

For "search by any text in any field", offset pagination over the whole table doesn't scale. Use a dedicated search index (Elastic, Meilisearch, Postgres `tsvector`) which has its own pagination semantics, usually score-based with cursors, not offset.

## Tradeoffs

Offset and cursor are not ranked; they fail in different places. Offset degrades with depth, because `OFFSET 100000` makes the database read and discard 100,000 rows to return 20. Cursor stays O(log N) at any depth, because `WHERE Id > 42` is an index seek. If your UI never goes past page 50 that difference is theoretical, while offset's ability to jump straight to page 47 is real.

Concurrent writes are the sharper distinction. Insert a row while a user pages by offset and everything after it shifts, so they see a row twice or skip one. A cursor is anchored to a value rather than a position, so new rows cannot shift it. Feeds, exports, and anything iterating a table that is being written to want cursors regardless of depth.

You pay for cursors in client complexity and lost features. No "page 47", no total count, and composite ordering means encoding both the sort column and the tie-breaker into the cursor, usually as base64 JSON so clients stop parsing it. That is a real cost for a back-office table of 3,000 rows.

Two rules are not tradeoffs. Cap the page size, because without a cap a single `pageSize=1000000` exhausts your memory. Always append the primary key as the final sort key, because ties in `Name` order arbitrarily and rows then land on two pages or on none.

Total count is where you do get to choose. It is natural metadata for offset pagination, and it costs a full filtered `COUNT(*)` on every request. At a few hundred thousand rows nobody notices. At 100 million the count dominates the response, and `hasMore: true` serves the user better than "Page 1 of 4,721,388" ever did.

Explicit filter parameters beat a query DSL for reasons that have nothing to do with performance. `?name=alex&minTotal=100` validates per-parameter and describes itself in OpenAPI; `?filter=name:alex,total>100` needs a parser and a spec you now maintain. When filters genuinely outgrow a query string, move to `POST /customers/search` with a body rather than inventing syntax.

## Alternatives

1. **Keyset pagination.** Same as cursor but uses the ordering column directly (e.g., `WHERE JoinedAt > '2024-05-01' AND Id > 42`). More flexible than Id-only cursors.
2. **Seek-based pagination** with composite cursors: for sorted-by-non-PK columns.
3. **Elasticsearch / OpenSearch.** For search-shaped queries; has its own scrolling API.
4. **OData / GraphQL.** Let clients shape filtering and pagination. More flexible; more complex.

## Follow-up Questions

- A user paginates page 1, page 2. While they read page 2, 100 new customers are added. What does page 3 look like in offset vs cursor?
- For 1M rows sorted by name with no Name index, what's the cost of `page=10000`?
- How would you encode a cursor for "sort by JoinedAt then Id" in a URL?
- Why is `COUNT(*)` slow on Postgres for large tables? (No `MIN/MAX` shortcut for filters; full scan or index scan.)
- A client requests `pageSize=0`. What do you return? (400, or coerce to default; document the convention.)

## Common Mistakes

- **No page size cap.** Client requests 1M items.
- **Unstable sort order.** Same row appears on multiple pages.
- **Total count on huge tables.** Query takes seconds.
- **Magic filter strings** in URLs (`?filter=name~alex`): no OpenAPI, no validation.
- **Cursor without ordering.** Clients see overlapping/missing items.
- **Combining offset with frequently-changing data.** UX inconsistency.
- **`OFFSET 100000`** without warning the user the page is slow.
