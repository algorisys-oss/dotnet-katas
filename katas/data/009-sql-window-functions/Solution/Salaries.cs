using Microsoft.EntityFrameworkCore;

namespace Solution;

public class Employee
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Department { get; set; } = "";
    public decimal Salary { get; set; }
}

public class SalaryDb : DbContext
{
    public SalaryDb(DbContextOptions<SalaryDb> options) : base(options) { }
    public DbSet<Employee> Employees => Set<Employee>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // SQLite has no native decimal — store as double so ORDER BY works.
        // Real DBs (SQL Server, Postgres) handle decimal natively; this conversion
        // is a SQLite-specific accommodation.
        b.Entity<Employee>().Property(e => e.Salary).HasConversion<double>();
    }
}

public sealed record SalaryRank(string Name, decimal Salary, int Rank);
public sealed record DepartmentSecondHighest(string Department, string Name, decimal Salary);

public static class WindowQueries
{
    // The classic "second-highest salary" — without window functions.
    // Ordered desc, skip(1), take(1). Falls down on ties (e.g., two people earn the max).
    public static Task<decimal?> SecondHighestNaiveAsync(SalaryDb db, CancellationToken ct) =>
        db.Employees
            .OrderByDescending(e => e.Salary)
            .Skip(1).Take(1)
            .Select(e => (decimal?)e.Salary)
            .FirstOrDefaultAsync(ct);

    // Distinct salaries first → robust to ties.
    public static async Task<decimal?> SecondHighestDistinctAsync(SalaryDb db, CancellationToken ct)
    {
        var salaries = await db.Employees
            .Select(e => e.Salary)
            .Distinct()
            .OrderByDescending(s => s)
            .Take(2)
            .ToListAsync(ct);

        return salaries.Count >= 2 ? salaries[1] : null;
    }

    // Window-style: get every employee with their rank within their department.
    // Uses raw SQL because EF Core doesn't translate ROW_NUMBER OVER PARTITION BY natively.
    public static async Task<List<SalaryRank>> RanksWithinDepartmentAsync(SalaryDb db, CancellationToken ct)
    {
        var sql = @"
            SELECT Name, Salary,
                   CAST(ROW_NUMBER() OVER (PARTITION BY Department ORDER BY Salary DESC) AS INTEGER) AS Rank
            FROM Employees
            ORDER BY Department, Rank";

        return await db.Database
            .SqlQueryRaw<SalaryRank>(sql)
            .ToListAsync(ct);
    }

    // Per-department second highest using a CTE.
    public static async Task<List<DepartmentSecondHighest>> SecondHighestPerDepartmentAsync(SalaryDb db, CancellationToken ct)
    {
        var sql = @"
            WITH ranked AS (
                SELECT Department, Name, Salary,
                       DENSE_RANK() OVER (PARTITION BY Department ORDER BY Salary DESC) AS Rank
                FROM Employees
            )
            SELECT Department, Name, Salary
            FROM ranked
            WHERE Rank = 2
            ORDER BY Department";

        return await db.Database
            .SqlQueryRaw<DepartmentSecondHighest>(sql)
            .ToListAsync(ct);
    }
}
