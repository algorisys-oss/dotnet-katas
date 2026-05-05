using Microsoft.EntityFrameworkCore;

namespace Solution;

public class Department
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Employee> Employees { get; set; } = new();
}

public class Employee
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int? DepartmentId { get; set; }            // nullable: contractor without a dept
    public Department? Department { get; set; }
}

public class CompanyDb : DbContext
{
    public CompanyDb(DbContextOptions<CompanyDb> options) : base(options) { }
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Department> Departments => Set<Department>();
}

public sealed record EmployeeWithDept(string EmployeeName, string? DepartmentName);
public sealed record DepartmentHeadcount(string DepartmentName, int Headcount);

public static class JoinQueries
{
    // INNER JOIN — keep only rows where BOTH sides have a match.
    // Employees with no department are dropped.
    public static Task<List<EmployeeWithDept>> InnerJoinAsync(CompanyDb db, CancellationToken ct) =>
        db.Employees
            .Join(db.Departments,
                e => e.DepartmentId,
                d => d.Id,
                (e, d) => new EmployeeWithDept(e.Name, d.Name))
            .ToListAsync(ct);

    // LEFT JOIN — keep ALL employees, even those without a department.
    // The DepartmentName is null for unmatched rows.
    public static Task<List<EmployeeWithDept>> LeftJoinAsync(CompanyDb db, CancellationToken ct) =>
        db.Employees
            .GroupJoin(db.Departments,
                e => e.DepartmentId,
                d => d.Id,
                (e, deps) => new { e, deps })
            .SelectMany(
                x => x.deps.DefaultIfEmpty(),
                (x, d) => new EmployeeWithDept(x.e.Name, d == null ? null : d.Name))
            .ToListAsync(ct);

    // Aggregate — headcount per department using GROUP BY equivalent.
    public static Task<List<DepartmentHeadcount>> HeadcountAsync(CompanyDb db, CancellationToken ct) =>
        db.Departments
            .Select(d => new DepartmentHeadcount(
                d.Name,
                db.Employees.Count(e => e.DepartmentId == d.Id)))
            .ToListAsync(ct);

    // CROSS JOIN — every employee paired with every department. Rare but useful for
    // exhaustive computations (matrix-shaped reports).
    public static Task<List<(string Employee, string Department)>> CrossJoinAsync(CompanyDb db, CancellationToken ct) =>
        db.Employees.SelectMany(
            e => db.Departments,
            (e, d) => new ValueTuple<string, string>(e.Name, d.Name))
            .ToListAsync(ct);
}
