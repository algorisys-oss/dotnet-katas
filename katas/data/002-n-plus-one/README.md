---
id: data/002-n-plus-one
title: "This endpoint fires 201 SQL queries for 200 users. Why, and how do you fix it?"
topic: data
subtopic: ef-core
difficulty: mid
companies: [Microsoft, Amazon, Paytm, Razorpay]
tags: [ef-core, n-plus-one, include, projection, lazy-loading]
estimated_minutes: 25
---

## Problem

The candidate is shown this EF Core query and told the logs show 201 SQL statements for a request that should return 200 users with their latest order:

```csharp
public record UserSummary(string Name, decimal? LastOrderTotal);

public List<UserSummary> GetSummaries()
{
    var users = _db.Users.ToList();
    return users.Select(u => new UserSummary(
        u.Name,
        u.Orders.OrderByDescending(o => o.CreatedAt).FirstOrDefault()?.Total
    )).ToList();
}
```

1. Walk through the SQL that gets emitted. Why 201?
2. Fix it so exactly **one** query goes to the database.
3. The interviewer says "I want the HTTP response shape unchanged." What's the cleanest fix that keeps `UserSummary` as-is?
4. When would `Include` be the *wrong* fix here?

## Clarifying Questions

- Is lazy-loading enabled on the `DbContext`? (`UseLazyLoadingProxies` changes the failure mode.)
- How many orders per user on average? (Affects whether `Include` vs projection matters.)
- Is the endpoint paginated? If so, is the `ToList()` before or after the page clause?

## Solution

```csharp
public List<UserSummary> GetSummaries()
{
    return _db.Users
        .Select(u => new UserSummary(
            u.Name,
            u.Orders
                .OrderByDescending(o => o.CreatedAt)
                .Select(o => (decimal?)o.Total)
                .FirstOrDefault()
        ))
        .ToList();
}
```

One query, translated by EF Core to something like:

```sql
SELECT u."Name",
       (SELECT o."Total"
        FROM "Orders" o
        WHERE o."UserId" = u."Id"
        ORDER BY o."CreatedAt" DESC
        LIMIT 1) AS "LastOrderTotal"
FROM "Users" u;
```

## Walkthrough

The bug is the boundary between **LINQ-to-SQL** and **LINQ-to-Objects**.

- `_db.Users.ToList()` is a terminal call on an `IQueryable<User>`. EF Core translates it to `SELECT * FROM Users` and materialises the full list into memory. That's query #1.
- `users.Select(u => ...)` is now `IEnumerable<User>.Select` — pure LINQ-to-Objects. For each `User`, accessing `u.Orders` is what pulls the trigger:
  - **Without lazy-loading proxies:** `u.Orders` is an unloaded `ICollection<Order>` (often empty or null), so `FirstOrDefault()` returns null. You get 1 query total but silently wrong results.
  - **With lazy-loading proxies:** the property getter calls back into the context to issue `SELECT * FROM Orders WHERE UserId = @p`. That happens once per user. 200 users = 200 extra queries. 201 total.

EF Core's translation pipeline can combine `Users` and a per-row `Orders` subquery into a **single** SQL statement — but only if the whole expression tree is a single `IQueryable` expression. The moment you break it with `.ToList()` or any client-side iteration, each subsequent `u.Orders` is a new round-trip.

```text
Broken version — expression tree severed:

   IQueryable<User>  ──► ToList() ──► List<User>  (1 SQL)
                                       │
                                       ▼ foreach user
                                   u.Orders (lazy-load) ──► 200 SQL
                                   OR
                                   u.Orders (unloaded)  ──► wrong answer

Fixed version — single expression tree:

   IQueryable<User>
     .Select(u => new UserSummary(u.Name,
                                   u.Orders.OrderByDescending(...).FirstOrDefault().Total))
     .ToList()
                                   ▲
   Everything above ToList() is a LINQ expression — EF Core walks the tree
   and emits ONE SQL with a correlated subquery for the max order.
```

## Tradeoffs

- **Projection (the fix above) is usually cheapest.** Returns only the columns you need, no change-tracking overhead, one round-trip. The output type (`UserSummary`) is an anonymous record, so there's nothing to track.
- **`Include(u => u.Orders)` would fetch all orders for every user.** Correctness yes, but if a user has 10k orders you just dragged every one of them over the wire to look at the latest. It also forces change-tracking on the full graph unless you add `AsNoTracking()`. Use when you actually need the orders, not just a summary field.
- **Lazy-loading proxies fix correctness but make the N+1 invisible in code review.** The broken query *looks* identical to the fixed one. Easy to ship, hard to diagnose. Prefer explicit loading or projection.
- **Split queries (`AsSplitQuery()`)** avoid the cartesian explosion when you `Include` multiple collections, but they're still multiple round-trips. They solve a different problem (wide JOINs), not this one.

## Alternatives

1. **Explicit join + group-by-first.** Write the join manually with a group and `Max(CreatedAt)` correlate. Works, harder to read, and EF Core's projection handles this already.
2. **Fetch users and last orders separately, join in memory.**
   ```csharp
   var users = _db.Users.Select(u => new { u.Id, u.Name }).ToList();
   var ids = users.Select(u => u.Id).ToList();
   var lastOrders = _db.Orders
       .Where(o => ids.Contains(o.UserId))
       .GroupBy(o => o.UserId)
       .Select(g => new { UserId = g.Key, Total = g.OrderByDescending(o => o.CreatedAt).First().Total })
       .ToDictionary(x => x.UserId, x => (decimal?)x.Total);
   return users.Select(u => new UserSummary(u.Name, lastOrders.GetValueOrDefault(u.Id))).ToList();
   ```
   Two queries but tractable and works even when the single-query projection is too complex for EF Core's translator.
3. **Stored procedure / SQL view.** Ship a view that returns the summary shape; EF maps it as a keyless entity. Pays off when the same shape is used from 20 endpoints.
4. **Dapper.** Drop EF for this one call. See `data/004-dapper-vs-efcore` for when that's the right move.

## Follow-up Questions

- With `AsNoTracking().Include(...)`, which is faster for a 10k-row list: eager loading, lazy loading, or projection? Sketch the memory diagram.
- If the user has *zero* orders, what does `u.Orders.OrderByDescending(...).FirstOrDefault()?.Total` compile to on SQL Server? (Hint: watch the nullable.)
- How do you detect N+1 in CI? (Options: EF interceptor that counts per-request queries; MiniProfiler; log-based thresholds.)
- `Include` forces tracking. Under what condition would forgetting `AsNoTracking()` slow the page down more than the N+1 itself?

## Common Mistakes

- Calling `.ToList()` mid-query to "make LINQ easier" and accidentally turning the rest into client-side evaluation.
- Fixing an N+1 with `Include` when only one scalar from the child was needed — now dragging tens of MB across the wire.
- Assuming lazy-loading proxies solve the problem. They mask it; per-user round-trips still happen.
- Writing the fix, verifying locally with 10 users, and not noticing that the translator fell back to client eval in production when a nullable comparator got involved. Always check the logs for `'X' could not be translated`.
