using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class BulkImportTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly DbContextOptions<AppDb> _opts;

    public BulkImportTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _opts = new DbContextOptionsBuilder<AppDb>().UseSqlite(_conn).Options;
        using var db = new AppDb(_opts);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private static IEnumerable<Order> Rows(int n) =>
        Enumerable.Range(1, n).Select(i => new Order { Customer = $"c{i}", Total = i });

    [Fact]
    public void Broken_inserts_everything()
    {
        using var db = new AppDb(_opts);
        Assert.Equal(500, BulkImport.Broken(db, Rows(500)));

        using var verify = new AppDb(_opts);
        Assert.Equal(500, verify.Orders.Count());
    }

    [Fact]
    public void Fixed_inserts_everything_and_empties_tracker()
    {
        using var db = new AppDb(_opts);
        Assert.Equal(2500, BulkImport.Fixed(db, Rows(2500), batchSize: 500));

        Assert.Equal(0, db.ChangeTracker.Entries<Order>().Count());

        using var verify = new AppDb(_opts);
        Assert.Equal(2500, verify.Orders.Count());
    }

    [Fact]
    public void Fixed_handles_non_batch_multiple_remainder()
    {
        using var db = new AppDb(_opts);
        Assert.Equal(2501, BulkImport.Fixed(db, Rows(2501), batchSize: 500));

        using var verify = new AppDb(_opts);
        Assert.Equal(2501, verify.Orders.Count());
    }
}
