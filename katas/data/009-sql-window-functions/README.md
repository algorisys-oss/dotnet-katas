---
id: data/009-sql-window-functions
title: "Second-highest salary, per-department ranks — window functions and CTEs"
topic: data
subtopic: sql
difficulty: mid
companies: []
tags: [sql, window-function, cte, row_number, dense_rank, ef-core]
estimated_minutes: 22
---

## Problem

The classic interview SQL question:

> "Write a SQL solution for 'find the second-highest salary' or 'get each employee with their manager.'"

Build LINQ + raw SQL solutions running on real SQLite via EF Core that demonstrate:

1. **Naive second-highest** — `OrderByDescending().Skip(1).Take(1)`. Works when ties don't exist.
2. **Distinct second-highest** — handles tied top salaries.
3. **`ROW_NUMBER() OVER (PARTITION BY Department ORDER BY Salary DESC)`** — per-department ranks.
4. **CTE + `DENSE_RANK`** — second-highest per department, treating ties as one rank.

Then explain why "second-highest salary" is a trap — what does "second" mean when two people earn the same?

## Clarifying Questions

- Are ties at the top one position or two? Affects `RANK` vs `DENSE_RANK` vs `ROW_NUMBER`.
- Per-department or company-wide?
- "Second-highest" in distinct salaries, or the second row by salary order?
- Is the data large enough that subqueries hurt? Window functions usually win on big tables.

## Solution

```csharp
// Naive — Skip(1).Take(1) breaks on ties at the top.
public static Task<decimal?> SecondHighestNaiveAsync(SalaryDb db, CancellationToken ct) =>
    db.Employees.OrderByDescending(e => e.Salary)
        .Skip(1).Take(1)
        .Select(e => (decimal?)e.Salary)
        .FirstOrDefaultAsync(ct);

// Distinct + Skip — robust to ties.
public static async Task<decimal?> SecondHighestDistinctAsync(SalaryDb db, CancellationToken ct)
{
    var salaries = await db.Employees
        .Select(e => e.Salary).Distinct()
        .OrderByDescending(s => s).Take(2).ToListAsync(ct);
    return salaries.Count >= 2 ? salaries[1] : null;
}

// Window function via raw SQL (EF Core LINQ doesn't translate OVER).
public static async Task<List<SalaryRank>> RanksWithinDepartmentAsync(SalaryDb db, CancellationToken ct) =>
    await db.Database.SqlQueryRaw<SalaryRank>(@"
        SELECT Name, Salary,
               CAST(ROW_NUMBER() OVER (PARTITION BY Department ORDER BY Salary DESC) AS INTEGER) AS Rank
        FROM Employees
        ORDER BY Department, Rank")
    .ToListAsync(ct);
```

## Walkthrough

### "Second-highest salary" — three different questions

```text
Employees:  Alex 100k   Priya 120k   Bob 80k    Charlie 120k

Q1: "second row by salary, descending"
    → Skip(1).Take(1) = Priya OR Charlie, whichever is second after sort.
    → Returns 120k. Often NOT what was meant.

Q2: "second-highest distinct salary"
    → Distinct salaries [120k, 100k, 80k] → second is 100k.
    → The kata's `SecondHighestDistinctAsync` answers this.

Q3: "person with the second-highest salary"
    → Could be Alex (the only one at 100k).
    → If we want a person, we'd return Alex.
```

In an interview, **clarify before coding**. The naive `Skip(1).Take(1)` answer is a trap — it works for some inputs and breaks on ties. The interviewer's "good answer" usually uses DISTINCT or a window function.

### Window functions — the SQL primer

```sql
ROW_NUMBER() OVER (PARTITION BY Department ORDER BY Salary DESC) AS Rank
```

Reads as: "for each Department partition, order rows by Salary descending and assign a 1-based row number."

```text
Employees in IT:           Window result:
  Alex   100k               Alex    rank 2
  Priya  120k               Priya   rank 1
  Bob     80k               Bob     rank 3

Employees in HR:
  Sneha   90k               Sneha   rank 1
  Arjun   70k               Arjun   rank 3
  Meera   90k               Meera   rank 2
```

Window functions are **non-aggregating**: every input row produces an output row. Contrast with `GROUP BY` which collapses rows.

### `ROW_NUMBER` vs `RANK` vs `DENSE_RANK` — the tie-breaking trio

Same data, three different rank functions:

```text
                    ROW_NUMBER  RANK  DENSE_RANK
  Sneha   90k         1          1     1
  Meera   90k         2          1     1
  Arjun   70k         3          3     2
```

- **`ROW_NUMBER`** — assigns sequential 1, 2, 3 even on ties; arbitrary tie-breaker.
- **`RANK`** — same rank for ties, then **skips** the next number(s). 1, 1, 3.
- **`DENSE_RANK`** — same rank for ties, then **continues** without skipping. 1, 1, 2.

The kata's per-department-second-highest uses `DENSE_RANK` — "the second-highest distinct salary" semantic. With `RANK`, the same query returns nothing for HR (rank 2 is skipped). With `ROW_NUMBER`, it returns Meera or Sneha arbitrarily.

### CTEs — Common Table Expressions

```sql
WITH ranked AS (
    SELECT Department, Name, Salary,
           DENSE_RANK() OVER (PARTITION BY Department ORDER BY Salary DESC) AS Rank
    FROM Employees
)
SELECT Department, Name, Salary
FROM ranked
WHERE Rank = 2
ORDER BY Department
```

A CTE names a temporary result set you can reference once or many times in the main query. Reads top-down: define `ranked`, then filter it.

Without CTEs, the same query needs a subquery:

```sql
SELECT Department, Name, Salary
FROM (
    SELECT Department, Name, Salary,
           DENSE_RANK() OVER (PARTITION BY Department ORDER BY Salary DESC) AS Rank
    FROM Employees
) AS ranked
WHERE Rank = 2
```

CTE form is usually more readable for non-trivial queries. Performance is identical in modern engines.

### EF Core and window functions — raw SQL territory

EF Core 7+ added `EF.Functions` for some database functions, but **window functions over partitioned ranks are not yet translated from LINQ**. Two paths:

**1. Raw SQL via `SqlQueryRaw<T>`:**

```csharp
db.Database.SqlQueryRaw<SalaryRank>(@"
    SELECT Name, Salary, CAST(ROW_NUMBER() OVER (PARTITION BY Department ORDER BY Salary DESC) AS INTEGER) AS Rank
    FROM Employees")
.ToListAsync(ct);
```

The result is mapped to a record/class with matching property names.

**2. Database views**: define a view with the window function in the DB schema, then query it via EF Core like any table. Cleaner if the same window query is reused across the app.

For one-off analytics queries, raw SQL is fine. For repeated patterns, push them into views or stored procedures.

### `SqlQueryRaw` safety

Always parameterise:

```csharp
db.Database.SqlQuery<int>($"SELECT Salary FROM Employees WHERE Department = {dept}")
// Generates a parameterised query — safe.

db.Database.SqlQueryRaw<int>($"SELECT Salary FROM Employees WHERE Department = '{dept}'")
// Concatenated into the SQL string — INJECTION RISK.
```

Use `SqlQuery` (interpolated) when interpolating values; use `SqlQueryRaw` only when the SQL is fully constant.

### Other window function patterns

Beyond ranking:

- **Running totals**: `SUM(Salary) OVER (ORDER BY Id ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)`.
- **Lag / lead**: `LAG(Salary, 1) OVER (ORDER BY Id)` — value of the previous row.
- **Per-row averages**: `AVG(Salary) OVER (PARTITION BY Department)` — same value for every row in the partition.
- **First/last**: `FIRST_VALUE(Name) OVER (PARTITION BY Department ORDER BY Salary DESC)`.

These are mid/senior interview territory. They replace SQL gymnastics with self-explanatory `OVER` clauses.

### Performance — index the partition + order columns

For `OVER (PARTITION BY Department ORDER BY Salary DESC)` to be fast on a large table:

```csharp
modelBuilder.Entity<Employee>()
    .HasIndex(e => new { e.Department, e.Salary });
```

A composite index on (Department, Salary) lets the engine compute the window function with a single index scan. Without it, sort-then-window is O(N log N) per query.

For 1M employees, the difference is sub-second vs minutes. See `data/008-keys-and-indexes-basics`.

### Performance compared to subquery alternatives

```sql
-- Window function (modern):
SELECT *, ROW_NUMBER() OVER (PARTITION BY Department ORDER BY Salary DESC) AS Rank
FROM Employees;

-- Equivalent without window functions (correlated subquery):
SELECT e.*, (SELECT COUNT(*) + 1 FROM Employees e2
             WHERE e2.Department = e.Department AND e2.Salary > e.Salary) AS Rank
FROM Employees e;
```

The correlated subquery is `O(N²)` — for each row, scan all rows in the same partition. Window function is `O(N)` after sort. For non-trivial table sizes, the difference is dramatic.

Use window functions where available. They're standard in PostgreSQL, SQL Server, MySQL 8+, SQLite 3.25+. Some legacy systems (older MySQL, Access) lack them — fall back to subqueries.

## Tradeoffs

- **Window functions over correlated subqueries** — cleaner, faster on large data.
- **CTE for readability** — named result sets read top-down.
- **`DENSE_RANK` for "second distinct"**, `ROW_NUMBER` for "give me one row per partition", `RANK` for olympic-style ties.
- **Raw SQL in EF Core** is fine for queries the LINQ provider doesn't translate. Document why.
- **Database views** for windowed queries reused across the app.

## Alternatives

1. **Database view** — encapsulate the window function in SQL once.
2. **Stored procedure** — useful when the query is complex and needs DB-side optimisation hints.
3. **Materialised view** (Postgres) — pre-compute and cache the windowed result for fast reads. Refresh manually or on schedule.
4. **Computed column** with the rank stored — for a small table where the cost is acceptable.
5. **Application-side ranking** — load all rows, rank in C#. Only viable for small tables.

## Follow-up Questions

- The interviewer says "what if there are ties at every salary?" How does each rank function behave?
- Why is `DENSE_RANK` more useful than `RANK` for "Nth distinct value" queries?
- For 100M employees, would you compute per-department rank in SQL or in the application? (SQL — let the DB do it.)
- Why doesn't EF Core LINQ support `OVER` translation?
- Convert "manager and their direct reports" into a window query. (Hint: not a window — that's a self-join.)

## Common Mistakes

- **`Skip(1).Take(1)`** for second-highest — silently returns wrong answer on ties.
- **`RANK` when `DENSE_RANK` is meant** — finds nothing for "second" when ties exist.
- **String-concatenated SQL in `SqlQueryRaw`** — injection risk.
- **No index on partition + order columns** — slow on large tables.
- **Window function in a `WHERE`** — illegal; use a subquery or CTE.
- **Forgetting `ORDER BY` inside `OVER`** — undefined ordering, undefined ranks.
