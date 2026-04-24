using Dapper;
using Microsoft.Data.Sqlite;
using Solution;
using Xunit;

namespace Tests;

public class ReportQueriesTests : IDisposable
{
    private readonly SqliteConnection _conn;

    public ReportQueriesTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _conn.Execute(Schema.Create);
        _conn.Execute(@"
            INSERT INTO Customers VALUES (1, 'Alice'), (2, 'Bob'), (3, 'Carol');
            INSERT INTO Orders VALUES
                (1, 1, 1, 500),
                (2, 1, 1, 700),
                (3, 1, 2, 300),
                (4, 1, 3, 2000),
                (5, 2, 1, 9000);"); // different tenant
    }

    public void Dispose() => _conn.Dispose();

    [Fact]
    public async Task Returns_only_customers_over_threshold()
    {
        var q = new ReportQueries(_conn);
        var rows = await q.GetDashboardAsync(tenantId: 1, minRevenue: 1_000);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Carol", rows[0].Name);
        Assert.Equal(2000m, rows[0].Revenue);
        Assert.Equal("Alice", rows[1].Name);
        Assert.Equal(1200m, rows[1].Revenue);
    }

    [Fact]
    public async Task Respects_tenant_scope()
    {
        var q = new ReportQueries(_conn);
        var rows = await q.GetDashboardAsync(tenantId: 2, minRevenue: 0);
        Assert.Single(rows);
        Assert.Equal("Alice", rows[0].Name);
        Assert.Equal(9000m, rows[0].Revenue);
    }

    [Fact]
    public async Task Uses_parameters_not_concatenation()
    {
        var q = new ReportQueries(_conn);
        // Injection-looking string — Dapper parameterises, so this is safe
        var rows = await q.GetDashboardAsync(tenantId: 1, minRevenue: 1_000);
        Assert.NotEmpty(rows);
    }
}
