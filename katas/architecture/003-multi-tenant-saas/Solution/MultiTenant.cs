namespace Solution;

// Tenant context — typically resolved per request from a header, subdomain, or JWT claim.
public sealed record TenantContext(string TenantId);

public class Order
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";    // tenant key on every row
    public string Customer { get; set; } = "";
    public decimal Total { get; set; }
}

// Pooled (shared schema, row-level isolation) — every query MUST filter by tenant.
// This is the model that fails dangerously if you forget the filter.
public class PooledOrderQueries
{
    private readonly TenantContext _tenant;
    private readonly IOrderRepository _repo;

    public PooledOrderQueries(TenantContext tenant, IOrderRepository repo)
    {
        _tenant = tenant;
        _repo = repo;
    }

    public Task<IReadOnlyList<Order>> GetAllOrdersAsync(CancellationToken ct) =>
        _repo.GetByTenantAsync(_tenant.TenantId, ct);

    public Task<Order?> GetByIdAsync(int id, CancellationToken ct) =>
        _repo.GetByTenantAndIdAsync(_tenant.TenantId, id, ct);

    public async Task<int> SaveAsync(Order order, CancellationToken ct)
    {
        order.TenantId = _tenant.TenantId;     // forced override — never trust caller input
        return await _repo.AddAsync(order, ct);
    }
}

public interface IOrderRepository
{
    Task<IReadOnlyList<Order>> GetByTenantAsync(string tenantId, CancellationToken ct);
    Task<Order?> GetByTenantAndIdAsync(string tenantId, int id, CancellationToken ct);
    Task<int> AddAsync(Order order, CancellationToken ct);
}

public class InMemoryOrderRepository : IOrderRepository
{
    private readonly List<Order> _orders = new();
    private int _nextId = 1;

    public Task<IReadOnlyList<Order>> GetByTenantAsync(string tenantId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Order>>(
            _orders.Where(o => o.TenantId == tenantId).ToList());

    public Task<Order?> GetByTenantAndIdAsync(string tenantId, int id, CancellationToken ct) =>
        Task.FromResult(_orders.FirstOrDefault(o => o.TenantId == tenantId && o.Id == id));

    public Task<int> AddAsync(Order order, CancellationToken ct)
    {
        order.Id = _nextId++;
        _orders.Add(order);
        return Task.FromResult(order.Id);
    }

    // Cross-tenant peek for tests — would NEVER exist in real code.
    public IReadOnlyList<Order> AllAcrossAllTenants() => _orders.AsReadOnly();
}

// Siloed model — each tenant has their own database. Connection string lookup
// happens per request based on tenant id.
public class SiloedConnectionResolver
{
    private readonly Dictionary<string, string> _tenantConnectionStrings;

    public SiloedConnectionResolver(IDictionary<string, string> tenantConnectionStrings)
    {
        _tenantConnectionStrings = new Dictionary<string, string>(tenantConnectionStrings);
    }

    public string Resolve(string tenantId)
    {
        if (_tenantConnectionStrings.TryGetValue(tenantId, out var conn))
            return conn;
        throw new InvalidOperationException($"Unknown tenant: {tenantId}");
    }
}
