using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Solution;
using Xunit;

namespace Tests;

public class ProductApiTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        ProductApi.Configure(builder.Services);

        _app = builder.Build();
        ProductApi.MapEndpoints(_app);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task POST_creates_product_returns_201_with_Location()
    {
        var resp = await _client.PostAsJsonAsync("/products", new ProductCreate("Phone", 50000m));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.True(resp.Headers.Location is not null);
        Assert.StartsWith("/products/", resp.Headers.Location!.ToString());

        var created = await resp.Content.ReadFromJsonAsync<Product>();
        Assert.NotNull(created);
        Assert.Equal("Phone", created!.Name);
    }

    [Fact]
    public async Task POST_with_invalid_body_returns_400_with_validation_problem()
    {
        var resp = await _client.PostAsJsonAsync("/products", new ProductCreate("", -10m));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("name", body);
    }

    [Fact]
    public async Task GET_existing_returns_200_missing_returns_404()
    {
        var created = (await (await _client.PostAsJsonAsync("/products", new ProductCreate("Laptop", 90000m)))
            .Content.ReadFromJsonAsync<Product>())!;

        var ok = await _client.GetAsync($"/products/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var missing = await _client.GetAsync("/products/99999");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task PUT_replaces_full_resource_and_is_idempotent()
    {
        var created = (await (await _client.PostAsJsonAsync("/products", new ProductCreate("Old", 100m)))
            .Content.ReadFromJsonAsync<Product>())!;

        // Replace twice with the same body; final state is identical.
        var first = await _client.PutAsJsonAsync($"/products/{created.Id}", new ProductUpdate("New", 200m));
        var second = await _client.PutAsJsonAsync($"/products/{created.Id}", new ProductUpdate("New", 200m));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var firstBody = await first.Content.ReadFromJsonAsync<Product>();
        var secondBody = await second.Content.ReadFromJsonAsync<Product>();
        Assert.Equal(firstBody!.Name, secondBody!.Name);
        Assert.Equal(firstBody.Price, secondBody.Price);
    }

    [Fact]
    public async Task PUT_on_missing_resource_returns_404()
    {
        var resp = await _client.PutAsJsonAsync("/products/99999",
            new ProductUpdate("X", 1m));
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task PATCH_updates_only_supplied_fields()
    {
        var created = (await (await _client.PostAsJsonAsync("/products", new ProductCreate("Phone", 50000m)))
            .Content.ReadFromJsonAsync<Product>())!;

        var patched = await _client.PatchAsJsonAsync($"/products/{created.Id}",
            new ProductPatch(Name: null, Price: 45000m));

        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var updated = await patched.Content.ReadFromJsonAsync<Product>();
        Assert.Equal("Phone", updated!.Name);    // unchanged
        Assert.Equal(45000m, updated.Price);     // updated
    }

    [Fact]
    public async Task DELETE_returns_204_first_time_and_404_after()
    {
        var created = (await (await _client.PostAsJsonAsync("/products", new ProductCreate("Headphones", 3000m)))
            .Content.ReadFromJsonAsync<Product>())!;

        var first = await _client.DeleteAsync($"/products/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await _client.DeleteAsync($"/products/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    [Fact]
    public async Task GET_list_returns_200_with_array()
    {
        await _client.PostAsJsonAsync("/products", new ProductCreate("A", 1m));
        await _client.PostAsJsonAsync("/products", new ProductCreate("B", 2m));

        var resp = await _client.GetAsync("/products");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var products = await resp.Content.ReadFromJsonAsync<List<Product>>();
        Assert.NotNull(products);
        Assert.True(products!.Count >= 2);
    }
}
