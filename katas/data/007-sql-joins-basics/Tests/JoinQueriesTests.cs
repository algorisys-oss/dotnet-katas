using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class JoinQueriesTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private DbContextOptions<CompanyDb> _options = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _options = new DbContextOptionsBuilder<CompanyDb>().UseSqlite(_conn).Options;

        await using var db = new CompanyDb(_options);
        await db.Database.EnsureCreatedAsync();

        var it = new Department { Name = "IT" };
        var hr = new Department { Name = "HR" };
        var finance = new Department { Name = "Finance" };
        db.Departments.AddRange(it, hr, finance);
        await db.SaveChangesAsync();

        db.Employees.AddRange(
            new Employee { Name = "Alex",  DepartmentId = it.Id },
            new Employee { Name = "Priya", DepartmentId = it.Id },
            new Employee { Name = "Bob",   DepartmentId = hr.Id },
            new Employee { Name = "Sneha", DepartmentId = null });   // contractor, no dept
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _conn.DisposeAsync();

    [Fact]
    public async Task Inner_join_drops_employees_without_a_department()
    {
        await using var db = new CompanyDb(_options);
        var rows = await JoinQueries.InnerJoinAsync(db, default);

        Assert.Equal(3, rows.Count);     // Alex, Priya, Bob — Sneha dropped
        Assert.All(rows, r => Assert.NotNull(r.DepartmentName));
        Assert.DoesNotContain(rows, r => r.EmployeeName == "Sneha");
    }

    [Fact]
    public async Task Left_join_keeps_employees_without_a_department()
    {
        await using var db = new CompanyDb(_options);
        var rows = await JoinQueries.LeftJoinAsync(db, default);

        Assert.Equal(4, rows.Count);     // all 4
        var sneha = rows.Single(r => r.EmployeeName == "Sneha");
        Assert.Null(sneha.DepartmentName);    // no department
    }

    [Fact]
    public async Task Headcount_per_department_groups_correctly()
    {
        await using var db = new CompanyDb(_options);
        var rows = await JoinQueries.HeadcountAsync(db, default);

        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows.Single(r => r.DepartmentName == "IT").Headcount);
        Assert.Equal(1, rows.Single(r => r.DepartmentName == "HR").Headcount);
        Assert.Equal(0, rows.Single(r => r.DepartmentName == "Finance").Headcount);
    }

    [Fact]
    public async Task Cross_join_pairs_every_employee_with_every_department()
    {
        await using var db = new CompanyDb(_options);
        var rows = await JoinQueries.CrossJoinAsync(db, default);

        // 4 employees × 3 departments = 12 rows.
        Assert.Equal(12, rows.Count);
    }

    [Fact]
    public async Task Inner_join_does_not_include_departments_with_no_employees()
    {
        await using var db = new CompanyDb(_options);
        var rows = await JoinQueries.InnerJoinAsync(db, default);

        // Finance has no employees — should not appear in the results.
        Assert.DoesNotContain(rows, r => r.DepartmentName == "Finance");
    }
}
