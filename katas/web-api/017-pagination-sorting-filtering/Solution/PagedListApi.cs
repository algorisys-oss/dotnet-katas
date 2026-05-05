using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Solution;

public sealed record Customer(int Id, string Name, string Email, DateTime JoinedAt);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record CursorPage<T>(
    IReadOnlyList<T> Items,
    int? NextCursor);

public class CustomerStore
{
    public List<Customer> All { get; } = new();
}

public static class CustomerQueries
{
    // Offset-based pagination — natural for "page 3 of N" UIs. Cap PageSize.
    public static PagedResult<Customer> ListOffset(
        CustomerStore store,
        int page,
        int pageSize,
        string? nameContains,
        string sort,
        bool descending)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 100) pageSize = 100;     // hard cap

        IEnumerable<Customer> query = store.All;

        if (!string.IsNullOrWhiteSpace(nameContains))
            query = query.Where(c => c.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase));

        // Stable ordering — always include Id as a tie-breaker.
        query = sort.ToLowerInvariant() switch
        {
            "name" => descending ? query.OrderByDescending(c => c.Name).ThenBy(c => c.Id)
                                  : query.OrderBy(c => c.Name).ThenBy(c => c.Id),
            "joined" => descending ? query.OrderByDescending(c => c.JoinedAt).ThenBy(c => c.Id)
                                    : query.OrderBy(c => c.JoinedAt).ThenBy(c => c.Id),
            _ => descending ? query.OrderByDescending(c => c.Id) : query.OrderBy(c => c.Id),
        };

        var materialised = query.ToList();
        var total = materialised.Count;
        var items = materialised.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new PagedResult<Customer>(
            Items: items,
            Page: page,
            PageSize: pageSize,
            TotalCount: total,
            TotalPages: (int)Math.Ceiling(total / (double)pageSize));
    }

    // Cursor-based — better for large or fast-changing datasets. Skip avoids the
    // "page drifts as data changes" issue, doesn't require a total count, and
    // doesn't slow down on deep pages (no large OFFSET).
    public static CursorPage<Customer> ListByCursor(
        CustomerStore store,
        int? afterId,
        int pageSize)
    {
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 100) pageSize = 100;

        var ordered = store.All.OrderBy(c => c.Id);
        var query = afterId.HasValue
            ? ordered.SkipWhile(c => c.Id <= afterId.Value)
            : ordered;

        var page = query.Take(pageSize + 1).ToList();
        var hasMore = page.Count > pageSize;
        if (hasMore) page = page.Take(pageSize).ToList();

        var nextCursor = hasMore ? page[^1].Id : (int?)null;
        return new CursorPage<Customer>(page, nextCursor);
    }
}

public static class PagedListApi
{
    public static void Configure(IServiceCollection services)
    {
        services.AddSingleton<CustomerStore>();
    }

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/customers", (
            CustomerStore store,
            int page = 1,
            int pageSize = 20,
            string? name = null,
            string sort = "id",
            bool desc = false) =>
        {
            var result = CustomerQueries.ListOffset(store, page, pageSize, name, sort, desc);
            return Results.Ok(result);
        });

        app.MapGet("/customers/cursor", (
            CustomerStore store,
            int? after = null,
            int pageSize = 20) =>
        {
            var result = CustomerQueries.ListByCursor(store, after, pageSize);
            return Results.Ok(result);
        });
    }
}
