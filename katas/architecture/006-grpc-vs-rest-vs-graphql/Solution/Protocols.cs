namespace Solution;

// This kata is mostly discussion-shaped (no single "correct" code). The Solution
// shows tiny illustrative shapes for each protocol style — enough to anchor the
// tradeoff conversation in something concrete.

public sealed record Product(int Id, string Name, decimal Price, int StockUnits);

// REST — resources + HTTP verbs + JSON. The most common shape.
public class RestStyleApi
{
    private readonly Dictionary<int, Product> _store = new();

    public Product Get(int id) =>
        _store.TryGetValue(id, out var p)
            ? p
            : throw new KeyNotFoundException($"Product {id}");

    public Product Create(Product p)
    {
        _store[p.Id] = p;
        return p;
    }

    public IReadOnlyList<Product> List(int skip, int take) =>
        _store.Values.Skip(skip).Take(take).ToList();
}

// gRPC — strongly typed RPC, contract-first via .proto. Code generated.
// Typical signature returns a typed message; here we hand-model what code-gen would emit.
public sealed record GetProductRequest(int Id);
public sealed record GetProductResponse(Product Product);

public sealed record ListProductsRequest(int Skip, int Take);
public sealed record ListProductsResponse(IReadOnlyList<Product> Products);

public class GrpcStyleService
{
    private readonly Dictionary<int, Product> _store = new();

    public Task<GetProductResponse> GetProductAsync(GetProductRequest req, CancellationToken ct) =>
        Task.FromResult(new GetProductResponse(_store[req.Id]));

    public Task<ListProductsResponse> ListProductsAsync(ListProductsRequest req, CancellationToken ct) =>
        Task.FromResult(new ListProductsResponse(_store.Values.Skip(req.Skip).Take(req.Take).ToList()));
}

// GraphQL — clients shape the response. The server resolves only the fields asked for.
// Tiny illustrative implementation: client sends field selectors; server returns matching data.
public class GraphQlStyleResolver
{
    private readonly Dictionary<int, Product> _store = new();

    public Dictionary<string, object?> Query(int id, ISet<string> fields)
    {
        var p = _store[id];
        var result = new Dictionary<string, object?>();
        if (fields.Contains("id")) result["id"] = p.Id;
        if (fields.Contains("name")) result["name"] = p.Name;
        if (fields.Contains("price")) result["price"] = p.Price;
        if (fields.Contains("stockUnits")) result["stockUnits"] = p.StockUnits;
        return result;
    }

    public IReadOnlyList<Dictionary<string, object?>> QueryAll(ISet<string> fields) =>
        _store.Values.Select(p =>
        {
            var result = new Dictionary<string, object?>();
            if (fields.Contains("id")) result["id"] = p.Id;
            if (fields.Contains("name")) result["name"] = p.Name;
            if (fields.Contains("price")) result["price"] = p.Price;
            return result;
        }).ToList();

    public void Add(Product p) => _store[p.Id] = p;
}

public static class TestSeed
{
    public static void SeedAll(RestStyleApi rest, GrpcStyleService grpc, GraphQlStyleResolver graphQl)
    {
        var products = new[]
        {
            new Product(1, "Phone", 50000m, 12),
            new Product(2, "Laptop", 95000m, 4),
            new Product(3, "Headphones", 3000m, 50)
        };
        foreach (var p in products)
        {
            rest.Create(p);
            graphQl.Add(p);
        }
        // grpc seed via reflection-friendly setter would go here in a real test
    }
}
