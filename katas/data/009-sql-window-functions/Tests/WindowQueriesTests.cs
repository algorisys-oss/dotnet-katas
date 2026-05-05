using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class WindowQueriesTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private DbContextOptions<SalaryDb> _options = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _options = new DbContextOptionsBuilder<SalaryDb>().UseSqlite(_conn).Options;

        await using var db = new SalaryDb(_options);
        await db.Database.EnsureCreatedAsync();

        db.Employees.AddRange(
            new Employee { Name = "Alex",   Department = "IT", Salary = 100_000m },
            new Employee { Name = "Priya",  Department = "IT", Salary = 120_000m },
            new Employee { Name = "Bob",    Department = "IT", Salary =  80_000m },
            new Employee { Name = "Sneha",  Department = "HR", Salary =  90_000m },
            new Employee { Name = "Arjun",  Department = "HR", Salary =  70_000m },
            new Employee { Name = "Meera",  Department = "HR", Salary =  90_000m });   // tie with Sneha

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _conn.DisposeAsync();

    [Fact]
    public async Task Naive_second_highest_works_when_top_is_unique()
    {
        await using var db = new SalaryDb(_options);
        // Top is 120k (Priya), second is 100k (Alex). Naive Skip(1).Take(1) returns 100k.
        var second = await WindowQueries.SecondHighestNaiveAsync(db, default);
        Assert.Equal(100_000m, second);
    }

    [Fact]
    public async Task Distinct_second_highest_handles_ties_in_top_position()
    {
        await using var db = new SalaryDb(_options);
        // Add a tie at the top: bring Priya up to match Alex's neighbour at 120k.
        var bonusPerson = new Employee { Name = "Tie-1", Department = "IT", Salary = 120_000m };
        db.Employees.Add(bonusPerson);
        await db.SaveChangesAsync();

        // Now two people earn 120k. Naive Skip(1).Take(1) would still return 120k (the second 120k row).
        // Distinct version returns the next-down salary, 100k.
        var distinct = await WindowQueries.SecondHighestDistinctAsync(db, default);
        Assert.Equal(100_000m, distinct);
    }

    [Fact]
    public async Task Ranks_within_department_uses_window_function()
    {
        await using var db = new SalaryDb(_options);
        var ranks = await WindowQueries.RanksWithinDepartmentAsync(db, default);

        // 6 employees → 6 rows.
        Assert.Equal(6, ranks.Count);

        // IT: Priya=1, Alex=2, Bob=3.
        var it = ranks.Where(r => new[] { "Priya", "Alex", "Bob" }.Contains(r.Name)).ToList();
        Assert.Equal(1, it.Single(r => r.Name == "Priya").Rank);
        Assert.Equal(2, it.Single(r => r.Name == "Alex").Rank);
        Assert.Equal(3, it.Single(r => r.Name == "Bob").Rank);
    }

    [Fact]
    public async Task Second_highest_per_department_via_CTE()
    {
        await using var db = new SalaryDb(_options);
        var rows = await WindowQueries.SecondHighestPerDepartmentAsync(db, default);

        // IT: second is Alex at 100k. (Priya is 1st at 120k.)
        var it = rows.SingleOrDefault(r => r.Department == "IT");
        Assert.NotNull(it);
        Assert.Equal("Alex", it!.Name);
        Assert.Equal(100_000m, it.Salary);

        // HR: Sneha + Meera tie at 90k (both rank 1 with DENSE_RANK).
        // Arjun at 70k is rank 2.
        var hr = rows.SingleOrDefault(r => r.Department == "HR");
        Assert.NotNull(hr);
        Assert.Equal("Arjun", hr!.Name);
        Assert.Equal(70_000m, hr.Salary);
    }

    [Fact]
    public async Task Distinct_returns_null_when_only_one_distinct_salary_exists()
    {
        // Wipe and seed with a single salary.
        await using var db = new SalaryDb(_options);
        await db.Employees.ExecuteDeleteAsync();
        db.Employees.AddRange(
            new Employee { Name = "Solo", Department = "X", Salary = 50_000m },
            new Employee { Name = "Twin", Department = "X", Salary = 50_000m });
        await db.SaveChangesAsync();

        var second = await WindowQueries.SecondHighestDistinctAsync(db, default);
        Assert.Null(second);
    }
}
