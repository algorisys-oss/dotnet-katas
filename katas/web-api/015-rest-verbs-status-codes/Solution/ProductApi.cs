using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;

namespace Solution;

public sealed record Product(int Id, string Name, decimal Price);
public sealed record ProductCreate(string Name, decimal Price);
public sealed record ProductUpdate(string Name, decimal Price);
public sealed record ProductPatch(string? Name, decimal? Price);

public class ProductStore
{
    private readonly ConcurrentDictionary<int, Product> _store = new();
    private int _nextId;

    public Product Add(ProductCreate dto)
    {
        var id = Interlocked.Increment(ref _nextId);
        var p = new Product(id, dto.Name, dto.Price);
        _store[id] = p;
        return p;
    }

    public Product? Get(int id) => _store.TryGetValue(id, out var p) ? p : null;
    public IReadOnlyCollection<Product> List() => _store.Values.ToList();

    public bool Replace(int id, ProductUpdate dto)
    {
        if (!_store.ContainsKey(id)) return false;
        _store[id] = new Product(id, dto.Name, dto.Price);
        return true;
    }

    public bool Patch(int id, ProductPatch dto)
    {
        if (!_store.TryGetValue(id, out var existing)) return false;
        _store[id] = existing with
        {
            Name = dto.Name ?? existing.Name,
            Price = dto.Price ?? existing.Price,
        };
        return true;
    }

    public bool Delete(int id) => _store.TryRemove(id, out _);
}

public static class ProductApi
{
    public static void Configure(IServiceCollection services)
    {
        services.AddSingleton<ProductStore>();
    }

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        // GET — read; idempotent and safe (no state change).
        app.MapGet("/products", (ProductStore store) => Results.Ok(store.List()));

        app.MapGet("/products/{id:int}", (int id, ProductStore store) =>
        {
            var p = store.Get(id);
            return p is null ? Results.NotFound() : Results.Ok(p);
        });

        // POST — create. Returns 201 Created with Location header.
        // NOT idempotent: same request twice creates two products with different IDs.
        app.MapPost("/products", (ProductCreate dto, ProductStore store) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Name))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["name"] = new[] { "name is required" }
                });

            if (dto.Price <= 0)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["price"] = new[] { "price must be positive" }
                });

            var created = store.Add(dto);
            return Results.Created($"/products/{created.Id}", created);
        });

        // PUT — replace. Idempotent: same body sent twice produces same final state.
        // 200 OK if replaced, 404 if not found, 204 also acceptable.
        app.MapPut("/products/{id:int}", (int id, ProductUpdate dto, ProductStore store) =>
        {
            if (!store.Replace(id, dto)) return Results.NotFound();
            return Results.Ok(store.Get(id));
        });

        // PATCH — partial update. Idempotent for same patch body, but conceptually
        // "merge these specific fields", not "replace the whole thing".
        app.MapPatch("/products/{id:int}", (int id, ProductPatch dto, ProductStore store) =>
        {
            if (!store.Patch(id, dto)) return Results.NotFound();
            return Results.Ok(store.Get(id));
        });

        // DELETE — remove. Idempotent: deleting twice returns 404 the second time
        // (or 204; both are valid choices).
        app.MapDelete("/products/{id:int}", (int id, ProductStore store) =>
        {
            return store.Delete(id) ? Results.NoContent() : Results.NotFound();
        });
    }
}
