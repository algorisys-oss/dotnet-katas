using System.Data;
using Dapper;

namespace Solution;

public sealed record DashboardRow(int CustomerId, string Name, int OrderCount, decimal Revenue);

public interface IReportQueries
{
    Task<IReadOnlyList<DashboardRow>> GetDashboardAsync(int tenantId, decimal minRevenue);
}

public sealed class ReportQueries : IReportQueries
{
    private const string Query = @"
        SELECT o.CustomerId, c.Name AS Name, COUNT(*) AS OrderCount, SUM(o.Total) AS Revenue
        FROM Orders o
        INNER JOIN Customers c ON c.Id = o.CustomerId
        WHERE o.TenantId = @TenantId
        GROUP BY o.CustomerId, c.Name
        HAVING SUM(o.Total) > @MinRevenue
        ORDER BY Revenue DESC;";

    private readonly IDbConnection _conn;
    public ReportQueries(IDbConnection conn) => _conn = conn;

    public async Task<IReadOnlyList<DashboardRow>> GetDashboardAsync(int tenantId, decimal minRevenue)
    {
        var rows = await _conn.QueryAsync<DashboardRow>(
            Query,
            new { TenantId = tenantId, MinRevenue = minRevenue });
        return rows.ToList();
    }
}

public static class Schema
{
    public const string Create = @"
        CREATE TABLE Customers (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);
        CREATE TABLE Orders (
            Id INTEGER PRIMARY KEY,
            TenantId INTEGER NOT NULL,
            CustomerId INTEGER NOT NULL REFERENCES Customers(Id),
            Total NUMERIC NOT NULL);";
}
