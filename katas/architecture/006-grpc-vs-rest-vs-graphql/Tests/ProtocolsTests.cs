using Solution;
using Xunit;

namespace Tests;

public class ProtocolsTests
{
    [Fact]
    public void Rest_returns_full_resource_per_request()
    {
        var rest = new RestStyleApi();
        rest.Create(new Product(1, "Phone", 50000m, 12));

        var p = rest.Get(1);

        Assert.Equal("Phone", p.Name);
        Assert.Equal(50000m, p.Price);
        Assert.Equal(12, p.StockUnits);
        // REST sent ALL fields whether the client wanted them or not.
    }

    [Fact]
    public async Task Grpc_uses_typed_request_response_shapes()
    {
        var grpc = new GrpcStyleService();
        // (skip seeding; not exposed via interface in this kata's stub)

        // The shape: Request → Response, typed. Code-gen handles wire format.
        var req = new GetProductRequest(1);
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            grpc.GetProductAsync(req, default));
    }

    [Fact]
    public void GraphQL_returns_only_fields_the_client_requested()
    {
        var resolver = new GraphQlStyleResolver();
        resolver.Add(new Product(1, "Phone", 50000m, 12));

        // Client asks for just id + name.
        var slim = resolver.Query(1, new HashSet<string> { "id", "name" });
        Assert.Equal(2, slim.Count);
        Assert.Equal(1, slim["id"]);
        Assert.Equal("Phone", slim["name"]);
        Assert.False(slim.ContainsKey("price"));        // not requested

        // Same resolver returns more when asked.
        var fat = resolver.Query(1, new HashSet<string> { "id", "name", "price", "stockUnits" });
        Assert.Equal(4, fat.Count);
    }

    [Fact]
    public void GraphQL_list_shape_mirrors_object_shape()
    {
        var resolver = new GraphQlStyleResolver();
        resolver.Add(new Product(1, "Phone", 50000m, 12));
        resolver.Add(new Product(2, "Laptop", 95000m, 4));

        var list = resolver.QueryAll(new HashSet<string> { "id", "name" });

        Assert.Equal(2, list.Count);
        Assert.All(list, p =>
        {
            Assert.True(p.ContainsKey("id"));
            Assert.True(p.ContainsKey("name"));
            Assert.False(p.ContainsKey("price"));
        });
    }

    [Fact]
    public void Rest_delivers_predictable_wire_size_GraphQL_varies_by_query()
    {
        var rest = new RestStyleApi();
        rest.Create(new Product(1, "Phone", 50000m, 12));

        var resolver = new GraphQlStyleResolver();
        resolver.Add(new Product(1, "Phone", 50000m, 12));

        // REST always returns 4 fields.
        var restResult = rest.Get(1);
        var restFieldCount = 4;     // Id, Name, Price, StockUnits — all serialised

        // GraphQL: client picks 2 fields → 2 in response.
        var slim = resolver.Query(1, new HashSet<string> { "id", "name" });
        Assert.Equal(2, slim.Count);

        // Difference: REST is predictable on the server, GraphQL on the client.
        Assert.True(slim.Count < restFieldCount);
    }
}
