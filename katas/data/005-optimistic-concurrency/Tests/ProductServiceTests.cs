using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class ProductServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly DbContextOptions<ShopDb> _opts;

    public ProductServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _opts = new DbContextOptionsBuilder<ShopDb>().UseSqlite(_conn).Options;
        using var db = new ShopDb(_opts);
        db.Database.EnsureCreated();
        db.Products.Add(new Product { Id = 1, Name = "Pen", Price = 10, Stock = 50 });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    [Fact]
    public async Task Update_with_matching_version_succeeds_and_bumps_version()
    {
        using var db = new ShopDb(_opts);
        var svc = new ProductService(db);
        var before = db.Products.AsNoTracking().Single(p => p.Id == 1);

        var updated = await svc.UpdateAsync(id: 1, price: 9, stock: null, clientVersion: before.Version);

        Assert.Equal(9, updated.Price);
        Assert.Equal(before.Version + 1, updated.Version);
    }

    [Fact]
    public async Task Update_with_stale_version_throws_conflict()
    {
        using var db1 = new ShopDb(_opts);
        using var db2 = new ShopDb(_opts);
        var svc1 = new ProductService(db1);
        var svc2 = new ProductService(db2);

        var initial = db1.Products.AsNoTracking().Single(p => p.Id == 1);

        await svc1.UpdateAsync(1, price: 9, stock: null, clientVersion: initial.Version);

        await Assert.ThrowsAsync<ConflictException>(() =>
            svc2.UpdateAsync(1, price: null, stock: 45, clientVersion: initial.Version));
    }

    [Fact]
    public async Task Simultaneous_updates_only_one_wins()
    {
        using var db1 = new ShopDb(_opts);
        using var db2 = new ShopDb(_opts);
        var svc1 = new ProductService(db1);
        var svc2 = new ProductService(db2);

        var initial = db1.Products.AsNoTracking().Single(p => p.Id == 1);

        await svc1.UpdateAsync(1, price: 9, stock: null, clientVersion: initial.Version);

        await Assert.ThrowsAsync<ConflictException>(() =>
            svc2.UpdateAsync(1, price: 8, stock: null, clientVersion: initial.Version));

        using var verify = new ShopDb(_opts);
        var p = verify.Products.Single();
        Assert.Equal(9m, p.Price);
    }
}
