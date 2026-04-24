using Microsoft.EntityFrameworkCore;

namespace Solution;

public sealed class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Order> Orders { get; set; } = new();
}

public sealed class Order
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public decimal Total { get; set; }
}

public sealed record UserSummary(string Name, decimal? LastOrderTotal);

public sealed class ShopDb : DbContext
{
    public ShopDb(DbContextOptions<ShopDb> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class UserSummaries
{
    private readonly ShopDb _db;
    public UserSummaries(ShopDb db) => _db = db;

    public List<UserSummary> Broken()
    {
        var users = _db.Users.ToList();
        return users.Select(u => new UserSummary(
            u.Name,
            u.Orders.OrderByDescending(o => o.CreatedAt).FirstOrDefault()?.Total
        )).ToList();
    }

    public List<UserSummary> Fixed()
    {
        return _db.Users
            .OrderBy(u => u.Id)
            .Select(u => new UserSummary(
                u.Name,
                u.Orders
                    .OrderByDescending(o => o.CreatedAt)
                    .Select(o => (decimal?)o.Total)
                    .FirstOrDefault()
            ))
            .ToList();
    }
}
