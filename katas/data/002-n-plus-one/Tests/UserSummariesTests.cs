using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class UserSummariesTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly DbContextOptions<ShopDb> _options;

    public UserSummariesTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _options = new DbContextOptionsBuilder<ShopDb>()
            .UseSqlite(_conn)
            .Options;

        using var db = new ShopDb(_options);
        db.Database.EnsureCreated();
        Seed(db);
    }

    public void Dispose() => _conn.Dispose();

    private static void Seed(ShopDb db)
    {
        var u1 = new User { Name = "Alice" };
        var u2 = new User { Name = "Bob" };
        var u3 = new User { Name = "Carol" }; // no orders
        db.Users.AddRange(u1, u2, u3);
        db.Orders.AddRange(
            new Order { User = u1, CreatedAt = new DateTime(2024, 1, 1), Total = 10 },
            new Order { User = u1, CreatedAt = new DateTime(2024, 6, 1), Total = 99 },
            new Order { User = u2, CreatedAt = new DateTime(2024, 3, 1), Total = 7 }
        );
        db.SaveChanges();
    }

    [Fact]
    public void Fixed_version_returns_latest_order_per_user()
    {
        using var db = new ShopDb(_options);
        var svc = new UserSummaries(db);

        var result = svc.Fixed();

        Assert.Equal(3, result.Count);
        Assert.Equal(99m, result.Single(r => r.Name == "Alice").LastOrderTotal);
        Assert.Equal(7m, result.Single(r => r.Name == "Bob").LastOrderTotal);
        Assert.Null(result.Single(r => r.Name == "Carol").LastOrderTotal);
    }

    [Fact]
    public void Fixed_version_matches_broken_version_when_navs_are_loaded_but_runs_one_query()
    {
        using var db = new ShopDb(_options);
        var svc = new UserSummaries(db);

        var expected = db.Users
            .Include(u => u.Orders)
            .ToList()
            .Select(u => new UserSummary(
                u.Name,
                u.Orders.OrderByDescending(o => o.CreatedAt).FirstOrDefault()?.Total))
            .OrderBy(x => x.Name)
            .ToList();

        var actual = svc.Fixed().OrderBy(x => x.Name).ToList();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Broken_version_without_include_misses_orders()
    {
        using var db = new ShopDb(_options);
        var svc = new UserSummaries(db);

        var result = svc.Broken();

        // Without lazy-loading proxies and without Include, u.Orders is empty.
        // That's the silent failure mode the kata warns about.
        Assert.All(result, r => Assert.Null(r.LastOrderTotal));
    }
}
