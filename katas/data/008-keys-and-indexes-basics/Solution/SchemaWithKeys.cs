using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Solution;

public class Customer
{
    public int Id { get; set; }                       // primary key — auto-increment by convention
    public string Email { get; set; } = "";           // unique index target
    public string Name { get; set; } = "";
    public List<Order> Orders { get; set; } = new();  // one-to-many
}

public class Order
{
    public int Id { get; set; }                       // primary key
    public int CustomerId { get; set; }                // foreign key
    public Customer Customer { get; set; } = null!;
    public DateTime OrderDate { get; set; }
    public decimal Total { get; set; }
}

public class ShopDb : DbContext
{
    public ShopDb(DbContextOptions<ShopDb> options) : base(options) { }
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Customer>(c =>
        {
            c.HasKey(x => x.Id);                       // explicit PK declaration
            c.HasIndex(x => x.Email).IsUnique();       // unique constraint via unique index
        });

        b.Entity<Order>(o =>
        {
            o.HasKey(x => x.Id);
            o.HasOne(x => x.Customer)
                .WithMany(c => c.Orders)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);     // delete orders when customer is deleted
            o.HasIndex(x => x.CustomerId);             // non-unique index for join lookups
            o.HasIndex(x => x.OrderDate);              // non-unique for date-range queries
        });
    }
}

public static class KeyOperations
{
    // Normal lookups by PK use the index automatically (Find / FindAsync).
    public static Task<Customer?> FindByIdAsync(ShopDb db, int id, CancellationToken ct) =>
        db.Customers.FindAsync(new object?[] { id }, ct).AsTask();

    // Lookup by unique-indexed column — also fast.
    public static Task<Customer?> FindByEmailAsync(ShopDb db, string email, CancellationToken ct) =>
        db.Customers.FirstOrDefaultAsync(c => c.Email == email, ct);

    // Cascade-delete demo — deleting a customer also deletes their orders due to the FK setup.
    public static async Task<int> DeleteCustomerAsync(ShopDb db, int customerId, CancellationToken ct)
    {
        var c = await db.Customers.FindAsync(new object?[] { customerId }, ct);
        if (c is null) return 0;
        db.Customers.Remove(c);
        return await db.SaveChangesAsync(ct);
    }
}
