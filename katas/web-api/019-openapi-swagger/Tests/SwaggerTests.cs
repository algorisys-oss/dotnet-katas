using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Solution;
using Xunit;

namespace Tests;

public class SwaggerTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public SwaggerTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Swagger_json_endpoint_is_served()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var json = await resp.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        Assert.Equal("Bookstore API", doc.RootElement.GetProperty("info").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Swagger_includes_all_endpoints()
    {
        var client = _factory.CreateClient();
        var json = await client.GetStringAsync("/swagger/v1/swagger.json");
        var doc = JsonDocument.Parse(json);

        var paths = doc.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/books", out _));
        Assert.True(paths.TryGetProperty("/books/{id}", out _));
        Assert.True(paths.TryGetProperty("/books/legacy", out _));
    }

    [Fact]
    public async Task Swagger_documents_response_types_for_endpoints()
    {
        var client = _factory.CreateClient();
        var json = await client.GetStringAsync("/swagger/v1/swagger.json");
        var doc = JsonDocument.Parse(json);

        var getBook = doc.RootElement.GetProperty("paths")
            .GetProperty("/books/{id}")
            .GetProperty("get");

        var responses = getBook.GetProperty("responses");
        Assert.True(responses.TryGetProperty("200", out _));
        Assert.True(responses.TryGetProperty("404", out _));
    }

    [Fact]
    public async Task Swagger_declares_bearer_security_scheme()
    {
        var client = _factory.CreateClient();
        var json = await client.GetStringAsync("/swagger/v1/swagger.json");
        var doc = JsonDocument.Parse(json);

        var schemes = doc.RootElement.GetProperty("components").GetProperty("securitySchemes");
        Assert.True(schemes.TryGetProperty("Bearer", out var bearer));
        Assert.Equal("apiKey", bearer.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Endpoints_actually_work_alongside_documentation()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/books");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var content = await resp.Content.ReadAsStringAsync();
        Assert.Contains("Clean Code", content);
    }
}
