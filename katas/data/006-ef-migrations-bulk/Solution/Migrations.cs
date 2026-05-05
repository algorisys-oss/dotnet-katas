using Microsoft.EntityFrameworkCore;

namespace Solution;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public bool Discontinued { get; set; }
}

public class ShopDb : DbContext
{
    public ShopDb(DbContextOptions<ShopDb> options) : base(options) { }
    public DbSet<Product> Products => Set<Product>();
}

public static class BulkUpdates
{
    // SLOW — load every row, mutate, SaveChanges. Sends N UPDATE statements.
    public static async Task<int> SlowBumpPriceAsync(ShopDb db, decimal increment, CancellationToken ct)
    {
        var products = await db.Products.ToListAsync(ct);
        foreach (var p in products) p.Price += increment;
        return await db.SaveChangesAsync(ct);
    }

    // FAST — translates to a single UPDATE SQL statement, no entity tracking, no per-row round-trip.
    public static async Task<int> FastBumpPriceAsync(ShopDb db, decimal increment, CancellationToken ct) =>
        await db.Products.ExecuteUpdateAsync(
            sp => sp.SetProperty(p => p.Price, p => p.Price + increment),
            ct);

    // Filtered bulk delete.
    public static async Task<int> DeleteDiscontinuedAsync(ShopDb db, CancellationToken ct) =>
        await db.Products.Where(p => p.Discontinued).ExecuteDeleteAsync(ct);

    // Conditional bulk update with WHERE.
    public static async Task<int> MarkCheapAsDiscontinuedAsync(ShopDb db, decimal threshold, CancellationToken ct) =>
        await db.Products
            .Where(p => p.Price < threshold)
            .ExecuteUpdateAsync(
                sp => sp.SetProperty(p => p.Discontinued, true),
                ct);
}
