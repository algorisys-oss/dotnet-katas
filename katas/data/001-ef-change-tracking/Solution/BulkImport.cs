using Microsoft.EntityFrameworkCore;

namespace Solution;

public sealed class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public decimal Total { get; set; }
}

public sealed class AppDb : DbContext
{
    public AppDb(DbContextOptions<AppDb> options) : base(options) { }
    public DbSet<Order> Orders => Set<Order>();
}

public static class BulkImport
{
    public static int Broken(AppDb db, IEnumerable<Order> rows)
    {
        foreach (var o in rows) db.Orders.Add(o);
        return db.SaveChanges();
    }

    public static int Fixed(AppDb db, IEnumerable<Order> rows, int batchSize = 1_000)
    {
        var saved = 0;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            var buffer = new List<Order>(batchSize);
            foreach (var o in rows)
            {
                buffer.Add(o);
                if (buffer.Count == batchSize)
                {
                    db.Orders.AddRange(buffer);
                    saved += db.SaveChanges();
                    db.ChangeTracker.Clear();
                    buffer.Clear();
                }
            }
            if (buffer.Count > 0)
            {
                db.Orders.AddRange(buffer);
                saved += db.SaveChanges();
                db.ChangeTracker.Clear();
            }
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = true;
        }
        return saved;
    }
}
