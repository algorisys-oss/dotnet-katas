using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class KeyTests : IAsyncLifetime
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
    }

    public async Task DisposeAsync() => await _conn.DisposeAsync();

    [Fact]
    public async Task Primary_key_is_auto_assigned_on_insert()
    {
        await using var db = new ShopDb(_options);
        var c = new Customer { Email = "alex@example.com", Name = "Alex" };
        db.Customers.Add(c);
        await db.SaveChangesAsync();

        Assert.True(c.Id > 0);   // auto-incremented
    }

    [Fact]
    public async Task Unique_index_prevents_duplicate_emails()
    {
        await using var db = new ShopDb(_options);
        db.Customers.Add(new Customer { Email = "duplicate@example.com", Name = "First" });
        await db.SaveChangesAsync();

        db.Customers.Add(new Customer { Email = "duplicate@example.com", Name = "Second" });
        var ex = await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("UNIQUE", ex.InnerException?.Message ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Foreign_key_links_orders_to_customer()
    {
        await using var db = new ShopDb(_options);
        var customer = new Customer { Email = "alex@example.com", Name = "Alex" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        db.Orders.AddRange(
            new Order { CustomerId = customer.Id, OrderDate = DateTime.UtcNow, Total = 100m },
            new Order { CustomerId = customer.Id, OrderDate = DateTime.UtcNow, Total = 250m });
        await db.SaveChangesAsync();

        await using var verify = new ShopDb(_options);
        var loaded = await verify.Customers
            .Include(c => c.Orders)
            .SingleAsync(c => c.Id == customer.Id);

        Assert.Equal(2, loaded.Orders.Count);
    }

    [Fact]
    public async Task Foreign_key_to_missing_customer_is_rejected()
    {
        await using var db = new ShopDb(_options);
        // Inserting an order with a CustomerId that doesn't exist violates the FK.
        db.Orders.Add(new Order { CustomerId = 99999, OrderDate = DateTime.UtcNow, Total = 1m });

        var ex = await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public async Task Cascade_delete_removes_child_orders_when_customer_deleted()
    {
        await using var db = new ShopDb(_options);
        var customer = new Customer { Email = "byebye@example.com", Name = "Sneha" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        db.Orders.AddRange(
            new Order { CustomerId = customer.Id, OrderDate = DateTime.UtcNow, Total = 50m },
            new Order { CustomerId = customer.Id, OrderDate = DateTime.UtcNow, Total = 75m });
        await db.SaveChangesAsync();

        await KeyOperations.DeleteCustomerAsync(db, customer.Id, default);

        await using var verify = new ShopDb(_options);
        Assert.Equal(0, await verify.Customers.CountAsync(c => c.Id == customer.Id));
        Assert.Equal(0, await verify.Orders.CountAsync(o => o.CustomerId == customer.Id));
    }

    [Fact]
    public async Task FindByEmail_works_via_the_unique_index()
    {
        await using var db = new ShopDb(_options);
        db.Customers.Add(new Customer { Email = "indexed@example.com", Name = "Priya" });
        await db.SaveChangesAsync();

        await using var verify = new ShopDb(_options);
        var found = await KeyOperations.FindByEmailAsync(verify, "indexed@example.com", default);
        Assert.NotNull(found);
        Assert.Equal("Priya", found!.Name);

        var missing = await KeyOperations.FindByEmailAsync(verify, "ghost@example.com", default);
        Assert.Null(missing);
    }
}
