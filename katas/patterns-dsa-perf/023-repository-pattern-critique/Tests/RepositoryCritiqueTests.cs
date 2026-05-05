using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class RepositoryCritiqueTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private DbContextOptions<OrderDb> _options = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _options = new DbContextOptionsBuilder<OrderDb>().UseSqlite(_conn).Options;

        await using var db = new OrderDb(_options);
        await db.Database.EnsureCreatedAsync();
        db.Orders.AddRange(
            new Order { Customer = "alex", Total = 1000m, Shipped = true },
            new Order { Customer = "alex", Total = 500m, Shipped = true },
            new Order { Customer = "alex", Total = 2000m, Shipped = false },
            new Order { Customer = "priya", Total = 750m, Shipped = true });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _conn.DisposeAsync();

    [Fact]
    public async Task Generic_repo_returns_eagerly_loaded_collection()
    {
        await using var db = new OrderDb(_options);
        IGenericRepository<Order> repo = new GenericRepository<Order>(db);

        var all = await repo.GetAllAsync(default);

        Assert.Equal(4, all.Count());
        // Caller cannot do .Where(...) lazily — IEnumerable is materialised already.
    }

    [Fact]
    public async Task Order_queries_recent_for_customer()
    {
        await using var db = new OrderDb(_options);
        IOrderQueries queries = new OrderQueries(db);

        var recent = await queries.RecentForCustomerAsync("alex", 2, default);

        Assert.Equal(2, recent.Count);
        Assert.All(recent, o => Assert.Equal("alex", o.Customer));
    }

    [Fact]
    public async Task Order_queries_aggregates_in_database_not_memory()
    {
        await using var db = new OrderDb(_options);
        IOrderQueries queries = new OrderQueries(db);

        var total = await queries.TotalShippedRevenueAsync(default);

        // 1000 + 500 + 750 = 2250 (the unshipped 2000 is excluded)
        Assert.Equal(2250m, total);

        // Only the SUM result was returned from SQL — no entities materialised.
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task FindAsync_uses_change_tracker_first()
    {
        await using var db = new OrderDb(_options);
        var queries = new OrderQueries(db);

        var first = await queries.GetByIdAsync(1, default);
        var second = await queries.GetByIdAsync(1, default);   // returns the same instance from tracker

        Assert.Same(first, second);
    }
}
