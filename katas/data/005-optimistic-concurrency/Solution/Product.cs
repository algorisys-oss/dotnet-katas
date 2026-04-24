using Microsoft.EntityFrameworkCore;

namespace Solution;

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public int Version { get; set; }    // SQLite-friendly concurrency token, bumped manually
}

public sealed class ShopDb : DbContext
{
    public ShopDb(DbContextOptions<ShopDb> options) : base(options) { }
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>()
            .Property(p => p.Version)
            .IsConcurrencyToken();
    }

    public override int SaveChanges()
    {
        BumpVersions();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        BumpVersions();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void BumpVersions()
    {
        foreach (var e in ChangeTracker.Entries<Product>())
        {
            if (e.State == EntityState.Modified || e.State == EntityState.Added)
                e.Entity.Version++;
        }
    }
}

public sealed class ConflictException : Exception { public ConflictException() : base("stale") { } }

public sealed class ProductService
{
    private readonly ShopDb _db;
    public ProductService(ShopDb db) => _db = db;

    public async Task<Product> UpdateAsync(int id, decimal? price, int? stock, int clientVersion, CancellationToken ct = default)
    {
        var p = await _db.Products.FindAsync(new object?[] { id }, ct)
                ?? throw new KeyNotFoundException();

        if (p.Version != clientVersion)
            throw new ConflictException();

        if (price.HasValue) p.Price = price.Value;
        if (stock.HasValue) p.Stock = stock.Value;

        try
        {
            await _db.SaveChangesAsync(ct);
            return p;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException();
        }
    }
}
