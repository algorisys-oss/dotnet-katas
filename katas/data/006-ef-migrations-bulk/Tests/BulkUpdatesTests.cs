using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class BulkUpdatesTests : IAsyncLifetime
{
    private SqliteConnection _conn = null!;
    private DbContextOptions<ShopDb> _options = null!;

    public async Task InitializeAsync()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        await _conn.OpenAsync();
        _options = new DbContextOptionsBuilder<ShopDb>().UseSqlite(_conn).Options;

        await using var db = new ShopDb(_options);
        await db.Database.EnsureCreatedAsync();
        db.Products.AddRange(
            new Product { Name = "P1", Price = 100m, Discontinued = false },
            new Product { Name = "P2", Price = 50m, Discontinued = false },
            new Product { Name = "P3", Price = 25m, Discontinued = true },
            new Product { Name = "P4", Price = 200m, Discontinued = false });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _conn.DisposeAsync();

    [Fact]
    public async Task Slow_path_updates_every_row()
    {
        await using var db = new ShopDb(_options);
        var n = await BulkUpdates.SlowBumpPriceAsync(db, 10m, default);
        Assert.Equal(4, n);

        await using var verify = new ShopDb(_options);
        var prices = await verify.Products.OrderBy(p => p.Name).Select(p => p.Price).ToListAsync();
        Assert.Equal(new[] { 110m, 60m, 35m, 210m }, prices);
    }

    [Fact]
    public async Task Fast_path_updates_in_one_statement_and_returns_row_count()
    {
        await using var db = new ShopDb(_options);
        var n = await BulkUpdates.FastBumpPriceAsync(db, 5m, default);
        Assert.Equal(4, n);

        await using var verify = new ShopDb(_options);
        var prices = await verify.Products.OrderBy(p => p.Name).Select(p => p.Price).ToListAsync();
        Assert.Equal(new[] { 105m, 55m, 30m, 205m }, prices);
    }

    [Fact]
    public async Task Bulk_delete_filters_via_where_clause()
    {
        await using var db = new ShopDb(_options);
        var n = await BulkUpdates.DeleteDiscontinuedAsync(db, default);
        Assert.Equal(1, n);

        await using var verify = new ShopDb(_options);
        Assert.Equal(3, await verify.Products.CountAsync());
        Assert.False(await verify.Products.AnyAsync(p => p.Discontinued));
    }

    [Fact]
    public async Task Conditional_bulk_update_marks_only_matching_rows()
    {
        await using var db = new ShopDb(_options);
        var n = await BulkUpdates.MarkCheapAsDiscontinuedAsync(db, threshold: 60m, default);
        Assert.Equal(2, n);   // P2 (50) and P3 (25) — both already discontinued or now marked

        await using var verify = new ShopDb(_options);
        var marked = await verify.Products.Where(p => p.Discontinued).Select(p => p.Name).OrderBy(x => x).ToListAsync();
        Assert.Equal(new[] { "P2", "P3" }, marked);
    }

    [Fact]
    public async Task Fast_path_does_not_load_entities_into_change_tracker()
    {
        await using var db = new ShopDb(_options);

        await BulkUpdates.FastBumpPriceAsync(db, 1m, default);

        // ExecuteUpdateAsync bypasses the change tracker — nothing tracked.
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
