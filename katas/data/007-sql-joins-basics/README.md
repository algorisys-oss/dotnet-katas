---
id: data/007-sql-joins-basics
title: "INNER vs LEFT vs CROSS join — building a department report"
topic: data
subtopic: sql
difficulty: junior
companies: []
tags: [sql, joins, inner-join, left-join, ef-core, sqlite]
estimated_minutes: 18
---

## Problem

Beginner / Junior question:

> "Write or explain a SQL join to display employees with their department names."

You have `Employee` and `Department` tables linked by `DepartmentId`. Some employees (contractors) have a NULL `DepartmentId`. Some departments have no employees yet. Build LINQ-to-SQL queries (running on real SQLite via EF Core) that demonstrate:

1. **INNER JOIN** — only rows where both sides match.
2. **LEFT JOIN** — keep all employees, even those without a department.
3. **GROUP BY equivalent** — headcount per department.
4. **CROSS JOIN** — every employee paired with every department.

## Clarifying Questions

- Does NULL on the foreign key mean "unassigned" or "doesn't exist"? Affects whether INNER or LEFT is correct.
- Should departments with zero employees appear? Affects the join direction.
- Is performance a concern (10k+ rows)? Most joins benefit from indexes on the join keys.
- Are we querying via EF Core LINQ or raw SQL?

## Solution

```csharp
// INNER JOIN — drops rows with no match on either side.
public static Task<List<EmployeeWithDept>> InnerJoinAsync(CompanyDb db, CancellationToken ct) =>
    db.Employees.Join(db.Departments,
        e => e.DepartmentId,
        d => d.Id,
        (e, d) => new EmployeeWithDept(e.Name, d.Name))
    .ToListAsync(ct);

// LEFT JOIN — keep all employees; departmentName null for unmatched.
public static Task<List<EmployeeWithDept>> LeftJoinAsync(CompanyDb db, CancellationToken ct) =>
    db.Employees.GroupJoin(db.Departments,
        e => e.DepartmentId, d => d.Id,
        (e, deps) => new { e, deps })
    .SelectMany(x => x.deps.DefaultIfEmpty(),
        (x, d) => new EmployeeWithDept(x.e.Name, d == null ? null : d.Name))
    .ToListAsync(ct);
```

## Walkthrough

### The join types as Venn diagrams

```text
Tables:
  Employee:    Alex(IT)   Priya(IT)   Bob(HR)   Sneha(NULL)
  Department:  IT         HR          Finance

INNER JOIN — rows where BOTH sides match:
  ┌─────────┐
  │  ●──●   │   Alex×IT, Priya×IT, Bob×HR
  └─────────┘
  Drops: Sneha (no dept), Finance (no employee)
  Result count: 3

LEFT JOIN — all employees + matching dept (null if none):
  ┌─────────┐ ─┐
  │  ●──●   │  │   Alex×IT, Priya×IT, Bob×HR, Sneha×null
  └─────────┘  │
            ←──┘ all from left
  Drops: nothing on the left; Finance still excluded
  Result count: 4

RIGHT JOIN — symmetric to LEFT (all departments + matching employees):
  All departments, including Finance with null employee.
  Less common — usually rewritten as LEFT JOIN with sides swapped.

FULL OUTER JOIN — all of both:
  Alex×IT, Priya×IT, Bob×HR, Sneha×null, null×Finance
  Result count: 5
  Not supported by all databases (SQLite, MySQL); use UNION of left + right.

CROSS JOIN — every left × every right (Cartesian product):
  4 employees × 3 departments = 12 rows.
  Useful for exhaustive computations; never for everyday queries.
```

### Why "INNER" is the default — and the trap

When you write a join without qualifying, SQL defaults to INNER:

```sql
SELECT e.Name, d.Name
FROM Employees e
JOIN Departments d ON e.DepartmentId = d.Id
```

If your data model assumes nullable FKs (some employees can be unassigned), this **silently drops them** from the result. The bug looks like "the report is missing some people" — easy to miss until a user complains.

The fix: use LEFT JOIN intentionally when you want the parent-row guaranteed. The kata's `Inner_join_does_not_include_departments_with_no_employees` test makes this concrete — Finance is excluded, Sneha is excluded.

### LEFT JOIN in LINQ — the GroupJoin + SelectMany dance

EF Core's LINQ doesn't have a direct `LeftJoin` operator. The canonical pattern:

```csharp
db.Employees
    .GroupJoin(db.Departments,
        e => e.DepartmentId,
        d => d.Id,
        (e, deps) => new { e, deps })
    .SelectMany(
        x => x.deps.DefaultIfEmpty(),
        (x, d) => new { Employee = x.e, Department = d });
```

Reads as: "for each employee, group its matching departments; for each grouped row, flatten with `DefaultIfEmpty` so unmatched employees produce a single row with `Department == null`."

Verbose. EF Core 7+ added a more direct way:

```csharp
from e in db.Employees
join d in db.Departments on e.DepartmentId equals d.Id into deps
from d in deps.DefaultIfEmpty()
select new { e.Name, DepartmentName = d != null ? d.Name : null }
```

Both translate to `LEFT JOIN` in SQL.

### Headcount per department — GROUP BY territory

```csharp
db.Departments.Select(d => new DepartmentHeadcount(
    d.Name,
    db.Employees.Count(e => e.DepartmentId == d.Id)))
```

Translates to:

```sql
SELECT d.Name,
       (SELECT COUNT(*) FROM Employees e WHERE e.DepartmentId = d.Id) AS Headcount
FROM Departments d
```

Equivalent to `LEFT JOIN ... GROUP BY d.Name`. Either works; the subquery form is sometimes more readable in LINQ.

### CROSS JOIN — when?

Rarely in daily work. Examples:

- **Calendar tables** — every day × every metric for reporting matrices.
- **Permutation generation** — every employee × every project for scheduling.
- **Test data generation** — every (status, priority, region) combination for seeding.

`SelectMany` with no constraint produces a CROSS JOIN:

```csharp
db.Employees.SelectMany(e => db.Departments, (e, d) => ...)
```

If you accidentally write a CROSS JOIN on a 10k × 10k table, you have 100M rows. Always know your row counts.

### Self-join — the same table joined to itself

For "employee with their manager" patterns (employee.ManagerId → employee.Id):

```sql
SELECT e.Name AS Employee, m.Name AS Manager
FROM Employees e
LEFT JOIN Employees m ON e.ManagerId = m.Id
```

Same in EF Core LINQ — just join the same DbSet to itself. The "self" part is just two aliases.

### Performance — indexes on join keys

Joins are cheap when both sides are indexed on the join key. The PK on `Department.Id` is automatic. Add an index on `Employee.DepartmentId`:

```csharp
modelBuilder.Entity<Employee>().HasIndex(e => e.DepartmentId);
```

Without that index, joining a million-row Employees to Departments scans the whole table. With it, the SQL engine uses an index seek per department row. Order of magnitude difference.

See `data/008-keys-and-indexes-basics` for the cost trade-off.

### When NOT to join — denormalised reads

For very read-heavy queries on stable data (product catalogue, public reference data), **denormalise** by storing the joined data:

```csharp
public class ProductView   // a materialised view, not the write-side Product.
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string CategoryName { get; set; }    // denormalised
    public string BrandName { get; set; }       // denormalised
}
```

The read side has no joins. The write side updates the materialised view as part of its operations (or via projections in CQRS — see `architecture/002`).

Most apps don't need this; reach for it only when joins are the measured bottleneck.

## Tradeoffs

- **INNER JOIN** is the default but silently drops unmatched rows. Use LEFT JOIN when "all from this side" matters.
- **LEFT JOIN** in LINQ is verbose; the query syntax form is cleaner than method chains.
- **Subquery vs join for aggregates** — both translate to similar SQL. Pick the more readable form.
- **CROSS JOIN** is rare; double-check it's actually what you want.
- **Index the FK column** — the difference between fast and unusable on large tables.

## Alternatives

1. **Raw SQL via `FromSqlInterpolated`** — when LINQ generation is awkward or you need DB-specific features (window functions, CTEs).
2. **Compiled views** in EF Core for read-only DTOs.
3. **Dapper** for handcrafted SQL — see `data/004-dapper-vs-efcore`.
4. **Materialised views / read-side projections** — when joins dominate and the data is read-heavy.

## Follow-up Questions

- A LEFT JOIN with a `WHERE` clause on the right side accidentally turns into an INNER JOIN. Why? (Filtering on a possibly-null right column eliminates unmatched rows.)
- Why does PostgreSQL support FULL OUTER JOIN but SQLite doesn't?
- For 10k employees × 10k orders, what's the cost difference between an indexed and unindexed join?
- The same query joined three tables. Order of joins — does it matter to performance? (To the optimiser, usually not. Some hints help.)
- What's a self-join, and when have you used one?

## Common Mistakes

- **Default INNER JOIN** dropping nullable-FK rows silently.
- **No index on FK** — joins scan the table.
- **`WHERE` on a LEFT JOIN's right side** without `IS NULL` handling — turns the LEFT into an INNER.
- **CROSS JOIN by accident** when SelectMany has no `where` constraint linking the two sides.
- **Joining nullable to non-nullable PKs** — works but the optimiser can't always prove the relationship.
- **EF Core's `Include` confused with joins** — `Include` shapes the resulting object graph; the join behaviour is similar but the result-shape differs.
