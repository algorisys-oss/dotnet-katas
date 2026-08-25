---
id: web-api/019-openapi-swagger
title: "OpenAPI / Swagger in ASP.NET Core: accurate docs that don't drift"
topic: web-api
subtopic: api-design
difficulty: mid
companies: []
tags: [openapi, swagger, swashbuckle, documentation, api-design]
estimated_minutes: 18
---

## Problem

Junior / Mid interview question:

> "Why does API documentation matter, and how would you keep it accurate in an ASP.NET Core project?"

Build an ASP.NET Core API with Swashbuckle that:

1. Exposes a `/swagger/v1/swagger.json` OpenAPI spec.
2. Documents every endpoint with summary, description, response types, and status codes.
3. Declares a Bearer authentication scheme so the Swagger UI can authenticate.
4. Marks deprecated endpoints clearly.
5. Includes XML documentation comments in the spec.

Then explain why generated docs (OpenAPI from code) beat hand-written docs that always drift.

## Clarifying Questions

- Is this an internal API or public? Public usually wants polished docs and examples.
- Are there multiple versions to document? OpenAPI supports one doc per version.
- Are you using controllers or minimal APIs? Both work; metadata syntax differs.
- Should auth be in the spec? Yes: clients need to know how to authenticate.

## Solution

```csharp
// Program.cs
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Bookstore API",
        Version = "v1",
        Description = "...",
        Contact = new OpenApiContact { Name = "API Team", Email = "api@example.com" },
    });

    // Pull XML doc comments
    var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);

    // Bearer auth in the UI
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { ... });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { ... });
});

app.UseSwagger();
app.UseSwaggerUI();

// Endpoints
app.MapGet("/books/{id:int}", ...)
    .WithName("GetBook")
    .WithSummary("Retrieves a single book by id")
    .Produces<Book>(StatusCodes.Status200OK)
    .Produces(StatusCodes.Status404NotFound);
```

## Walkthrough

### Why docs in code beat hand-written docs

Hand-written API docs drift the moment someone changes a route. Six months later, the docs say `GET /products/{id}` but the code says `/api/v2/products/{id}`. Clients break; nobody knows whose fault it is.

**OpenAPI / Swagger** generates the spec from your code. Adding an endpoint or changing a return type updates the spec automatically. The docs are *always* aligned with the actual behaviour, because they're derived from the same source of truth.

### Swagger vs OpenAPI vs Swashbuckle

- **OpenAPI.** The spec format (originally called Swagger). A JSON / YAML schema describing your API.
- **Swagger UI.** A web page that renders the OpenAPI spec into an interactive playground.
- **Swashbuckle.** The .NET library that generates the OpenAPI spec from your code and bundles Swagger UI.

The names are confusing. In practice: write code, Swashbuckle emits OpenAPI, Swagger UI renders it.

### What's in the OpenAPI document

```json
{
  "openapi": "3.0.1",
  "info": { "title": "Bookstore API", "version": "v1" },
  "paths": {
    "/books/{id}": {
      "get": {
        "summary": "Retrieves a single book by id",
        "responses": {
          "200": { "description": "Found", "content": {...} },
          "404": { "description": "Not found" }
        }
      }
    }
  },
  "components": {
    "schemas": { "Book": {...} },
    "securitySchemes": { "Bearer": {...} }
  }
}
```

The kata's tests inspect `/swagger/v1/swagger.json` to verify each piece is present.

### Adding documentation in minimal APIs

```csharp
app.MapGet("/books/{id:int}", (int id) => ...)
    .WithName("GetBook")                                          // operationId for SDK gen
    .WithSummary("Retrieves a single book by id")                  // short description
    .WithDescription("Returns 404 when no such id exists.")        // longer prose
    .Produces<Book>(StatusCodes.Status200OK)                       // success response shape
    .Produces(StatusCodes.Status404NotFound)                       // explicit 404
    .ProducesValidationProblem()                                   // 400 with validation problem
    .WithTags("Books")                                              // groups in the UI
    .WithOpenApi();                                                 // enable richer metadata
```

`Produces<T>` declares the response type and status. Without it, the spec lacks the schema and clients don't know what to expect.

### XML doc comments

For DTO descriptions:

```csharp
/// <summary>A book in the catalogue.</summary>
public sealed record Book(int Id, string Title, string Author, decimal Price);
```

Enable `<GenerateDocumentationFile>true</GenerateDocumentationFile>` in the .csproj and call `c.IncludeXmlComments(...)`. The `<summary>` text appears in Swagger UI alongside the schema.

XML comments on parameters, return types, and exceptions all flow into the spec. The cost: every public type / member needs at least a one-line summary, or you'll see CS1591 warnings (suppressed by `<NoWarn>$(NoWarn);CS1591</NoWarn>`).

### Bearer auth in the UI: the canonical pattern

Without security definitions, Swagger UI doesn't have an "Authorize" button:

```csharp
c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
{
    In = ParameterLocation.Header,
    Description = "Paste a JWT here as: Bearer {token}",
    Name = "Authorization",
    Type = SecuritySchemeType.ApiKey,    // common pattern; could also be Http with scheme=bearer
    Scheme = "Bearer"
});
c.AddSecurityRequirement(new OpenApiSecurityRequirement
{
    [new OpenApiSecurityScheme
    {
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    }] = Array.Empty<string>()
});
```

After this, Swagger UI shows an "Authorize" button. Users paste their JWT once; subsequent requests through the UI include the `Authorization: Bearer <token>` header.

### Marking deprecated endpoints

```csharp
.WithMetadata(new Microsoft.AspNetCore.Http.EndpointDescriptionAttribute("[Deprecated]"))
```

Or for controllers:

```csharp
[Obsolete("Use /v2/books instead")]
[HttpGet("/legacy")]
public IActionResult LegacyList() => Ok(...);
```

Swagger UI strikes through deprecated endpoints. Clients can detect them programmatically from the spec's `"deprecated": true` field.

### Multiple API versions

For a versioned API:

```csharp
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Version = "v1" });
    c.SwaggerDoc("v2", new OpenApiInfo { Version = "v2" });
    // Mark each endpoint with .WithGroupName("v1") or "v2".
});

app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "v1");
    c.SwaggerEndpoint("/swagger/v2/swagger.json", "v2");
});
```

The UI shows a version dropdown.

### Generating client SDKs from the spec

Once you have a clean OpenAPI spec, you can generate clients automatically:

- **NSwag.** Generates C# clients (and TypeScript, Java, etc.) from the spec.
- **OpenAPI Generator.** Multi-language generator (Java, Python, Go, ...).
- **Refit.** Write a client interface; runtime calls the API. Combines well with OpenAPI for interface definition.

This means: write the API, generate the client, distribute via NuGet. No hand-coded HTTP plumbing for consumers.

### When to skip Swagger

For internal-only APIs called by exactly one client team that owns both ends, generated clients (gRPC, OpenAPI codegen) can replace Swagger UI entirely. The spec exists; the human-readable UI doesn't add value.

For public APIs, Swagger UI is table stakes. Developers expect it.

### Production deploy considerations

- **Don't expose Swagger in production** if the API is private and authentication-gated. The spec leaks endpoint shapes, which is reconnaissance for attackers.
- **Use `app.Environment.IsDevelopment()`** check or a config flag to gate.
- **Behind auth**: Swagger UI itself can be auth-gated.
- **Rate-limit the spec endpoint.** Same concerns as any other endpoint.

### `[ApiController]` and automatic responses

When using controllers with `[ApiController]`:

- Validation errors auto-return 400 with ValidationProblemDetails.
- Swashbuckle picks this up and adds 400 to every endpoint's responses.

For minimal APIs, `.ProducesValidationProblem()` does the equivalent.

### `Microsoft.AspNetCore.OpenApi` (.NET 9+): the new built-in

.NET 9 introduced `Microsoft.AspNetCore.OpenApi`: a native OpenAPI generator that avoids Swashbuckle for new projects:

```csharp
builder.Services.AddOpenApi();
app.MapOpenApi();   // /openapi/v1.json
```

Smaller, leaner, no Swagger UI by default (use a separate package for that). For new code on .NET 9+, prefer this. Existing Swashbuckle codebases can migrate gradually.

The kata uses Swashbuckle because it's the established choice and includes the UI out of the box.

## Tradeoffs

Generated docs win because drift is the real failure mode. Hand-written docs are accurate the day they are written and wrong the first time someone renames a route, and nobody finds out until a client breaks. Deriving the spec from the code makes disagreement impossible. What generation cannot produce is prose: why an endpoint exists, what the rate limits are, which errors are worth retrying. `.WithSummary` and `.WithDescription` are where that lives, and they are the part that still rots if nobody tends them.

The spec is only as good as what you declare. Without `Produces<Book>(200)` and `Produces(404)`, an endpoint appears as a path with no schema, so generated clients get `object` and consumers guess. That is the line between a spec you can build an SDK from and a list of URLs. XML comments are the cheap win for DTO schemas, and they cost a one-line `<summary>` on every public member or a project-wide CS1591 suppression.

Shipping Swagger UI to production is a security decision, not a convenience one. The spec enumerates every endpoint, parameter, and response shape, which is reconnaissance handed over for free on a private API. Gate it behind `IsDevelopment()` or auth. A public API is the opposite case, where developers expect the UI and its absence costs you adoption.

Swashbuckle against the built-in `Microsoft.AspNetCore.OpenApi` is a question of timing. The built-in generator is smaller and has no third-party dependency, and it ships no UI, so you add one. Swashbuckle brings the UI and years of extension points. New project on .NET 9 or later, take the built-in; a working Swashbuckle setup is not worth migrating on its own.

## Alternatives

1. **`Microsoft.AspNetCore.OpenApi`** (.NET 9+): the built-in.
2. **NSwag.** Generator that pairs Swashbuckle-like generation with stronger code generation.
3. **OpenAPI codegen tools.** Generate clients from the spec.
4. **Postman / Insomnia collections.** Alternative to Swagger UI for API exploration.
5. **AsyncAPI.** For event-driven APIs; OpenAPI is for HTTP only.

## Follow-up Questions

- A new endpoint is added but doesn't appear in Swagger. What did the developer forget?
- Why does Swashbuckle add empty `200` responses by default to every endpoint?
- Two versions of the API have different schemas. How do you serve both in Swagger UI?
- A team disables Swagger in production. How do they document the API for partners? (Static export of spec; share JSON file.)
- For internal APIs consumed only by one team, when is Swagger overkill?

## Common Mistakes

- **Endpoints not documented.** Swagger UI shows them but with empty descriptions.
- **`.Produces<T>` missing.** Clients see "200 OK" with no schema.
- **No security definition.** Swagger UI doesn't let users test authenticated endpoints.
- **XML doc generation off.** Swagger ignores your `<summary>` comments.
- **Swagger exposed in production** for private APIs: leaks endpoint shape to attackers.
- **Forgetting to update OpenAPI spec when versioning.** `info.version` says `v1` but endpoints are `v2`.
