using Microsoft.EntityFrameworkCore;

namespace Solution;

public class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public decimal Total { get; set; }
    public bool Shipped { get; set; }
}

public class OrderDb : DbContext
{
    public OrderDb(DbContextOptions<OrderDb> options) : base(options) { }
    public DbSet<Order> Orders => Set<Order>();
}

// THE ANTI-PATTERN — generic repository over EF Core.
// Hides EF behind a thin layer that adds nothing and removes everything useful.
public interface IGenericRepository<T> where T : class
{
    Task<T?> GetByIdAsync(int id, CancellationToken ct);
    Task<IEnumerable<T>> GetAllAsync(CancellationToken ct);
    Task AddAsync(T entity, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}

public class GenericRepository<T> : IGenericRepository<T> where T : class
{
    private readonly OrderDb _db;
    public GenericRepository(OrderDb db) => _db = db;

    public async Task<T?> GetByIdAsync(int id, CancellationToken ct) =>
        await _db.Set<T>().FindAsync(new object?[] { id }, ct);

    // Returns IEnumerable<T> — caller can no longer compose query before it hits DB.
    public async Task<IEnumerable<T>> GetAllAsync(CancellationToken ct) =>
        await _db.Set<T>().ToListAsync(ct);

    public async Task AddAsync(T entity, CancellationToken ct) =>
        await _db.Set<T>().AddAsync(entity, ct);

    public async Task SaveAsync(CancellationToken ct) =>
        await _db.SaveChangesAsync(ct);
}

// THE PRAGMATIC PATTERN — query objects / specific methods named after intent.
// Returns IQueryable when composition is needed, IReadOnlyList for materialised reads.
public interface IOrderQueries
{
    Task<Order?> GetByIdAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<Order>> RecentForCustomerAsync(string customer, int limit, CancellationToken ct);
    Task<decimal> TotalShippedRevenueAsync(CancellationToken ct);
}

public class OrderQueries : IOrderQueries
{
    private readonly OrderDb _db;
    public OrderQueries(OrderDb db) => _db = db;

    public async Task<Order?> GetByIdAsync(int id, CancellationToken ct) =>
        await _db.Orders.FindAsync(new object?[] { id }, ct);

    // Specific, named query — caller doesn't need to know LINQ details.
    public async Task<IReadOnlyList<Order>> RecentForCustomerAsync(string customer, int limit, CancellationToken ct) =>
        await _db.Orders
            .Where(o => o.Customer == customer)
            .OrderByDescending(o => o.Id)
            .Take(limit)
            .AsNoTracking()
            .ToListAsync(ct);

    // Aggregation that runs in SQL, not in .NET memory.
    public async Task<decimal> TotalShippedRevenueAsync(CancellationToken ct) =>
        await _db.Orders.Where(o => o.Shipped).SumAsync(o => o.Total, ct);
}
