using Solution;
using Xunit;

namespace Tests;

public class MultiTenantTests
{
    [Fact]
    public async Task Pooled_query_returns_only_current_tenant_orders()
    {
        var repo = new InMemoryOrderRepository();
        await repo.AddAsync(new Order { TenantId = "acme", Customer = "alex", Total = 100 }, default);
        await repo.AddAsync(new Order { TenantId = "globex", Customer = "priya", Total = 200 }, default);
        await repo.AddAsync(new Order { TenantId = "acme", Customer = "bob", Total = 50 }, default);

        var acmeQueries = new PooledOrderQueries(new TenantContext("acme"), repo);
        var orders = await acmeQueries.GetAllOrdersAsync(default);

        Assert.Equal(2, orders.Count);
        Assert.All(orders, o => Assert.Equal("acme", o.TenantId));
    }

    [Fact]
    public async Task Pooled_get_by_id_does_not_leak_other_tenant()
    {
        var repo = new InMemoryOrderRepository();
        var globexId = await repo.AddAsync(new Order { TenantId = "globex", Customer = "x", Total = 99 }, default);

        var acme = new PooledOrderQueries(new TenantContext("acme"), repo);
        var leaked = await acme.GetByIdAsync(globexId, default);

        Assert.Null(leaked);   // even though the id exists, it belongs to another tenant
    }

    [Fact]
    public async Task Save_overrides_caller_supplied_tenantId_with_current_context()
    {
        var repo = new InMemoryOrderRepository();
        var acme = new PooledOrderQueries(new TenantContext("acme"), repo);

        // Caller tries to write into another tenant by setting TenantId — should be overridden.
        await acme.SaveAsync(new Order { TenantId = "globex", Customer = "x", Total = 1 }, default);

        Assert.All(repo.AllAcrossAllTenants(), o => Assert.Equal("acme", o.TenantId));
    }

    [Fact]
    public void Siloed_resolver_returns_per_tenant_connection_string()
    {
        var resolver = new SiloedConnectionResolver(new Dictionary<string, string>
        {
            ["acme"] = "Server=acme.db;Database=acme",
            ["globex"] = "Server=globex.db;Database=globex"
        });

        Assert.Equal("Server=acme.db;Database=acme", resolver.Resolve("acme"));
        Assert.Equal("Server=globex.db;Database=globex", resolver.Resolve("globex"));
    }

    [Fact]
    public void Siloed_resolver_throws_for_unknown_tenant()
    {
        var resolver = new SiloedConnectionResolver(new Dictionary<string, string>());
        Assert.Throws<InvalidOperationException>(() => resolver.Resolve("ghost"));
    }
}
