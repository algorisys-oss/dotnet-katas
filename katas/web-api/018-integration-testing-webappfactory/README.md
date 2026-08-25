---
id: web-api/018-integration-testing-webappfactory
title: "Integration testing with WebApplicationFactory: full pipeline tests, swap dependencies"
topic: web-api
subtopic: testing
difficulty: mid
companies: []
tags: [testing, integration-test, webapplicationfactory, di-replacement, asp-net-core]
estimated_minutes: 22
---

## Problem

Junior / Mid interview question:

> "If you want to test the full request pipeline of an ASP.NET Core API, what kind of test do you write?"

Build:

1. A small ASP.NET Core app with a `GreetingService` that depends on `IClock`.
2. **Integration tests** using `WebApplicationFactory<Program>` that hit real endpoints over HTTP.
3. A test that **swaps a dependency** (`IClock` → `FixedClock`) so behaviour becomes deterministic.

Then explain the difference between unit and integration tests, and where each fits.

## Clarifying Questions

- Does the app talk to a real database, or are repos mocked? Affects test setup heaviness.
- Is the test using the same DI container as production, or a tweaked one?
- Do tests share a fixture (one `WebApplicationFactory` for the whole class) or set up per-test?
- Is the entry-point assembly an Exe? `WebApplicationFactory<TEntry>` requires it.

## Solution

```csharp
public class IntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public IntegrationTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Greet_endpoint_returns_personalised_message()
    {
        var client = _factory.CreateClient();
        var greeting = await client.GetFromJsonAsync<Greeting>("/greet/Priya");
        Assert.Contains("Priya", greeting!.Message);
    }
}

// Replace a service for tests: canonical pattern:
var morningFactory = _factory.WithWebHostBuilder(builder =>
{
    builder.ConfigureServices(services =>
    {
        services.RemoveAll<IClock>();
        services.AddSingleton<IClock>(new FixedClock(new DateTimeOffset(2024, 1, 1, 9, 0, 0, TimeSpan.Zero)));
    });
});
```

## Walkthrough

### Unit test vs integration test

```text
Unit test:
  ─────────
  GreetingService → IClock (mocked)
  
  Tests one class in isolation.
  Fast (microseconds).
  Doesn't validate routing, middleware, DI wiring, serialisation.

Integration test:
  ─────────────────
  HttpClient → ASP.NET pipeline → Routing → Middleware → DI → GreetingService → IClock
  
  Tests the wired-up application end-to-end.
  Slower (milliseconds).
  Validates: route templates, model binding, JSON serialisation, auth, filters.
```

A typical project has many unit tests for fast feedback on internal logic, plus a smaller integration suite for "did the routes wire up?".

### `WebApplicationFactory<TEntry>`: what it does

The factory:

1. Loads the entry-point assembly (the project containing the `Program` class).
2. Calls `Program.Main` (effectively) but with a **TestServer** instead of Kestrel.
3. Provides an `HttpClient` that talks to the in-memory test server: no real socket, no port conflict.

```csharp
var client = factory.CreateClient();
await client.GetAsync("/greet/Alex");
// → Goes through ALL real middleware, real DI, real endpoint binding.
```

Same code as production; only the transport changes (in-memory vs network).

### The `Program` class trick

To use `WebApplicationFactory<Program>`, the test must reference your `Program` type. With top-level statements (the default in modern ASP.NET Core), the compiler generates an `internal partial class Program`. Tests can't see it.

The fix:

```csharp
// Program.cs
var builder = WebApplication.CreateBuilder(args);
// ... configure ...
app.Run();

public partial class Program;   // ← makes the auto-generated class public
```

That single line is enough. Now `Program` is `public`; `WebApplicationFactory<Program>` works.

### Reusing config: separate `AppConfig`

The kata factors `Configure(services)` and `MapEndpoints(app)` into a static `AppConfig` class:

```csharp
public static class AppConfig
{
    public static void Configure(IServiceCollection services) { ... }
    public static void MapEndpoints(IEndpointRouteBuilder app) { ... }
}
```

`Program.cs` calls these. The factory uses the same `Program.cs` (compiled into the entry-point), so tests automatically pick up production's wiring.

### Replacing services for tests

```csharp
factory.WithWebHostBuilder(builder =>
{
    builder.ConfigureServices(services =>
    {
        services.RemoveAll<IClock>();
        services.AddSingleton<IClock>(new FixedClock(...));
    });
});
```

The order matters:

1. Production registers `services.AddSingleton<IClock, SystemClock>()` in `AppConfig.Configure`.
2. Test calls `RemoveAll<IClock>()` to nuke that registration.
3. Test re-adds with the test double.

Without `RemoveAll`, the DI container keeps both registrations and the resolver picks the last one. Confusion ensues. Always `RemoveAll` first.

### When to do this DI replacement

- **Time-dependent code**: replace `IClock` / `IDateTime` with a fixed-time double.
- **Random data**: replace `IRandomProvider` with deterministic seeds.
- **External APIs**: replace `IPaymentClient` with a fake that returns canned responses.
- **Database**: replace the real DbContext with an in-memory one OR keep the real one for integration confidence.

For DB-heavy services, a SQLite in-memory database often gives the best of both worlds: real SQL semantics, fast setup, no separate infrastructure.

### `IClassFixture` for shared setup

```csharp
public class IntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    public IntegrationTests(WebApplicationFactory<Program> factory) { ... }
}
```

xUnit creates one factory **per test class** and injects it into the constructor. All tests in the class share it. Saves the cost of standing up the host per test.

For tests that need different DI overrides, call `factory.WithWebHostBuilder(...)`; it returns a new factory without rebuilding from scratch.

### Gotchas

**Forgetting `<OutputType>Exe</OutputType>`**: `WebApplicationFactory` needs an entry-point assembly. The kata's Solution.csproj uses `Microsoft.NET.Sdk.Web` + `OutputType=Exe`.

**Wrong `Program` type parameter**: if your project has multiple `Program` classes (rare), specify the right one's namespace.

**Tests slower than expected**: each `factory.WithWebHostBuilder(...)` rebuilds the DI container. Cache them per scenario instead of building one per test.

**Cookie / auth state across tests**: `factory.CreateClient()` creates fresh state. If tests rely on session cookies, `factory.Server.CreateHandler()` gives more control.

**Real DB in tests**: integration tests can hit a real DB but become slower and more flaky. Use Testcontainers for SQL Server / Postgres in CI, or SQLite in-memory for speed.

### Test pyramid placement

```text
      ▲ slow, expensive, brittle, full-system
      │  E2E (browser)
      │
      │  Integration (WebApplicationFactory)  ← THIS KATA
      │
      │  Unit (Moq, in-process)
      │
      │  Static analysis (compiler, analysers)
      ▼ fast, cheap, robust, fragmentary
```

For an API-shaped service, unit tests cover business logic; integration tests cover routing / serialisation / DI; E2E (Playwright/Selenium) is rare unless there's a UI.

### What to test at the integration layer

✅ **Route binding**: does `GET /products/42` reach the right action?
✅ **Filters and middleware**: auth, exception handling, validation.
✅ **JSON shape**: response bodies match the expected contract.
✅ **Status codes**: 404, 400, 500 paths return correct codes.
✅ **DI wiring**: services resolve correctly in the configured environment.

❌ **Detailed business logic**: that's a unit test's job.
❌ **DB query plans**: not what integration tests are for.
❌ **Performance under load**: load tests, not unit/integration.

### Combining with mocks for external dependencies

For a controller that calls a payment gateway:

```csharp
factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
{
    s.RemoveAll<IPaymentGateway>();
    s.AddSingleton<IPaymentGateway>(new FakePaymentGateway(succeed: true));
}));
```

The integration test exercises the full controller + middleware path but uses a fake gateway. Best of both worlds: real plumbing, deterministic external call.

## Tradeoffs

The trade is coverage against speed, and the two suites answer different questions. A unit test on `GreetingService` runs in microseconds and cannot tell you the route template was wrong, the JSON casing changed, or a service failed to resolve. `WebApplicationFactory` exercises routing, model binding, middleware, filters, and DI in milliseconds. Neither replaces the other: keep business-logic branches in unit tests where a failure points at one class, and keep the integration suite small and aimed at wiring.

The factory costs one line of production code and hands you the real pipeline. `public partial class Program;` exists purely so the test project can name the compiler-generated entry-point type, which is a slightly odd thing to carry in production for tests' benefit and cheaper than every alternative. Transport is in-memory, so no port gets allocated and nothing is flaky about the network, while middleware and container are exactly production's.

`RemoveAll<T>` before `AddSingleton<T>` is the ordering that actually matters. Registering a test double without removing the production registration leaves both in the container and resolution takes the last one, which works right up until it does not and the test quietly exercises `SystemClock`. Remove first, every time.

Host construction is the cost that shows up as a slow suite. `IClassFixture<>` builds one host per test class, which is the right default. Every `WithWebHostBuilder` call builds another container, so a per-test override across a twenty-test class pays that twenty times. Cache the factory per scenario instead.

Real database against in-memory is the genuinely open question. SQLite in-memory gives real SQL semantics, real constraint violations, and millisecond setup, and it diverges from SQL Server or Postgres on specifics like certain date functions and schema operations. Testcontainers gives you the actual engine for seconds per run and a Docker dependency in CI. Start on SQLite and move only the tests SQLite lies about, rather than paying container startup across the whole suite.

## Alternatives

1. **Manual `TestServer` setup.** What older code does. More boilerplate.
2. **`Mvc.Testing` `TestServer` directly.** Finer control; rarely needed.
3. **Testcontainers.** Real Postgres / Redis / RabbitMQ in containers. Slower; high fidelity.
4. **End-to-end tests** with Playwright / Selenium: for UI-heavy apps.
5. **Contract tests** (Pact, Spec mate): for service-to-service compatibility.

## Follow-up Questions

- The factory wraps `Program`. What if `Program` has logic in `Main` that breaks under TestServer?
- Why does `services.RemoveAll<T>()` come before `services.AddSingleton<T>()` in test overrides?
- A test factory is shared across tests. How do you reset state between tests? (Per-test scope; explicit reset.)
- Tests pass locally but fail in CI. What's the most common cause? (Path resolution; test is finding a stale appsettings.json.)
- For a Blazor Server app, can you use `WebApplicationFactory`? (Yes, it's still ASP.NET Core under the hood.)

## Common Mistakes

- **Forgetting `public partial class Program;`**: test can't reference Program.
- **`OutputType=Library`** on the test SUT: `WebApplicationFactory` needs an Exe entry point.
- **Adding without removing first.** Both registrations live, last-wins is fragile.
- **Per-test factory creation.** Slow; use `IClassFixture<>`.
- **Real external HTTP calls in integration tests.** Flaky; replace with fakes.
- **Asserting on internal state** instead of HTTP responses: couples tests to implementation.
