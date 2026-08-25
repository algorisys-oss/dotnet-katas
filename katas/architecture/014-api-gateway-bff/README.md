---
id: architecture/014-api-gateway-bff
title: "API Gateway and Backend-For-Frontend: when each is the right facade"
topic: architecture
subtopic: api-design
difficulty: senior
companies: []
tags: [api-gateway, bff, facade, aggregation, microservices]
estimated_minutes: 22
---

## Problem

Senior interview question:

> "Would you introduce an API gateway or BFF layer, and why?"

Build:

1. Three downstream services (`IUserService`, `IOrderService`, `IRecommendationService`).
2. A **`WebBff`** that aggregates all three for a desktop dashboard.
3. A **`MobileBff`** that returns a slimmer shape for a mobile app.

Show how each BFF tailors its response to its consumer, and explain when this layer earns its keep vs becoming a "god service" anti-pattern.

## Solution

```csharp
public class WebBff
{
    public async Task<WebDashboard?> GetDashboardAsync(int userId, CancellationToken ct)
    {
        // Parallel fan-out.
        var userTask = _users.GetAsync(userId, ct);
        var ordersTask = _orders.GetForUserAsync(userId, ct);
        var recosTask = _recos.ForUserAsync(userId, ct);
        await Task.WhenAll(userTask, ordersTask, recosTask);

        var user = userTask.Result;
        if (user is null) return null;

        return new WebDashboard(
            UserId: user.Id,
            Name: user.Name,
            RecentOrders: ordersTask.Result.OrderByDescending(o => o.PlacedAt).Take(5).ToList(),
            Recommendations: recosTask.Result);
    }
}

public class MobileBff
{
    public async Task<MobileDashboard?> GetDashboardAsync(int userId, CancellationToken ct)
    {
        // Different downstreams (no recos), different shape, less data.
        // ...
        return new MobileDashboard(
            UserId: user.Id,
            FirstName: firstName,
            OrderCount: orders.Count,
            LastOrderTotal: lastOrder?.Total ?? 0m);
    }
}
```

## Walkthrough

### What "API Gateway" really means

An **API gateway** sits at the edge of your platform. Single entry point for clients; routes requests to internal services. Cross-cutting concerns happen here:

- **Authentication / token validation.** Once at the edge, not duplicated per service.
- **Rate limiting.** Global per-API-key limits.
- **Request logging / tracing.** Correlation id injection.
- **TLS termination.** Internal services can speak HTTP.
- **Routing / load balancing.** `/api/users/*` → user service, `/api/orders/*` → order service.

```text
[ Clients ] → [ API Gateway ] → ┬→ [ User Service ]
                                ├→ [ Order Service ]
                                └→ [ Inventory Service ]
```

Common implementations:

- **Azure API Management.** Managed gateway with policies (rate limit, transform, auth).
- **Kong / Tyk.** Open source gateways.
- **YARP** (Yet Another Reverse Proxy): Microsoft's .NET-based reverse proxy. In-process gateway.
- **Envoy.** Service-mesh sidecar pattern.

### What "Backend-For-Frontend" (BFF) means

Different from a generic gateway. A BFF is a service **dedicated to one client type**:

```text
[ Web app ] → [ Web BFF ] ──┐
                            ├→ [ User Service ]
[ Mobile ]  → [ Mobile BFF ]┤→ [ Order Service ]
                            └→ [ Recommendation Service ]
[ Partner ] → [ Partner BFF ]
```

Each BFF:

- Aggregates data from multiple internal services.
- Returns a **client-shaped response** (one call instead of three).
- Implements client-specific logic (mobile bandwidth optimisation, web personalisation).
- Owns its own deploy schedule: UI team can ship without coordinating with backend teams.

The kata shows the distinction:

- `WebBff.GetDashboardAsync` returns a rich `WebDashboard` with full names, paginated orders, recommendations.
- `MobileBff.GetDashboardAsync` returns a slimmer `MobileDashboard` with just first name, order count, last order amount. Doesn't even call the recommendation service.

### Gateway vs BFF: they overlap; the difference is intent

| | API Gateway | BFF |
|---|---|---|
| **Purpose** | Cross-cutting infrastructure (auth, rate-limit) | Client-shaped data aggregation |
| **Owner** | Platform team | UI / consumer team |
| **One per...** | Platform / public surface | Each client type (web, mobile, partner) |
| **Shape** | Pass-through with policies | Custom request/response shapes |

A small system might have a gateway that **also** does some BFF work: fine. A large system separates: edge gateway handles cross-cutting; per-client BFFs handle aggregation.

### Why fan out in parallel

```csharp
var userTask = _users.GetAsync(userId, ct);        // start
var ordersTask = _orders.GetForUserAsync(userId, ct);
var recosTask = _recos.ForUserAsync(userId, ct);
await Task.WhenAll(userTask, ordersTask, recosTask);  // wait for all
```

vs sequential:

```csharp
var user = await _users.GetAsync(userId, ct);     // wait
var orders = await _orders.GetForUserAsync(userId, ct);  // wait again
var recos = await _recos.ForUserAsync(userId, ct);
// total = user_latency + orders_latency + recos_latency
```

Parallel: total = max of the three latencies. For three calls of 50ms each, sequential is 150ms; parallel is 50ms. The kata's BFFs use `Task.WhenAll` for this reason.

When to NOT parallelise: when one call's result feeds the next (data dependencies). Then you're stuck with sequential.

### Failure handling: the partial-success question

What if one of the three downstreams fails?

```csharp
await Task.WhenAll(userTask, ordersTask, recosTask);   // throws if any failed
```

`Task.WhenAll` throws on any failure. For a BFF, you usually want **graceful degradation**:

- User service fails → can't return anything useful; surface 503.
- Recommendations fail → return dashboard without recos (empty list).
- Orders fail → return dashboard with empty order list and a warning.

```csharp
var userTask = _users.GetAsync(userId, ct);
var ordersTask = SafeAsync(() => _orders.GetForUserAsync(userId, ct), defaultValue: new List<OrderDto>());
var recosTask = SafeAsync(() => _recos.ForUserAsync(userId, ct), defaultValue: new List<string>());
```

Where `SafeAsync` catches exceptions and returns the default. The user gets a degraded but functional response. Critical for mobile UX where a partial dashboard beats an error screen.

### When BFFs become god services

The anti-pattern: BFF does too much.

- Direct DB access (bypasses microservices).
- Business logic that belongs in domain services.
- Per-feature endpoints multiplying without bound.
- Becomes the bottleneck: every team blocks on changes.

Counter-measures:

- **BFF only aggregates.** No business logic.
- **Owned by the consumer team.** UI team owns the web BFF, mobile team owns mobile BFF. They evolve at the consumer's pace.
- **Per-screen endpoints OK; per-business-rule endpoints NOT OK**. "Get dashboard for user X" is fine; "approve loan for user X" belongs in the loan service.

### When NOT to add a BFF

- **Small system, one consumer.** Direct calls are fine.
- **Mostly CRUD, single shape works for all clients.** Over-engineering.
- **Public APIs with diverse external consumers.** They all need different shapes; you'd be building a BFF per third party. Use API gateway with self-service customisation (GraphQL, OData) instead.

The kata's two-BFF pattern (web + mobile) is the canonical "this is worth it" case: two consumers with meaningfully different needs.

### GraphQL as an alternative

A single GraphQL endpoint lets each client query the shape it wants:

```graphql
# Web client query
query Dashboard($id: Int!) {
  user(id: $id) { name email joinedAt }
  orders(userId: $id, limit: 5) { id total placedAt }
  recommendations(userId: $id) { items }
}

# Mobile client query
query Dashboard($id: Int!) {
  user(id: $id) { name }
  orders(userId: $id) { total placedAt }
}
```

One server, many client shapes. Replaces multiple BFFs.

✅ **No BFF code per client.** The schema covers everyone.
✅ **Clients pick fields.** Natural mobile bandwidth saving.
❌ **N+1 problems** unless you wire DataLoader.
❌ **Caching is harder** than REST (every query is unique).
❌ **Authorisation per field** is more complex.

GraphQL works well as an internal aggregator. For high-traffic scenarios with caching needs, BFFs may still be the right call.

### YARP: for in-process gateway in .NET

```csharp
builder.Services.AddReverseProxy()
    .LoadFromMemory(new[]
    {
        new RouteConfig { ... },
    },
    new[]
    {
        new ClusterConfig { ... }
    });
app.MapReverseProxy();
```

YARP is Microsoft's reverse proxy library for .NET. Use cases:

- Build a custom gateway in C# (no Kong / nginx required).
- Add custom logic mid-pipeline (token transform, header injection).
- A/B test routing.

For most teams, a managed gateway (APIM) is easier than running YARP. But YARP is the right answer when you need code-level control of the proxy logic.

### Tracing across the BFF

Every BFF call fans out to multiple services. Distributed tracing matters:

```csharp
using var activity = ActivitySource.StartActivity("WebBff.GetDashboard");
activity?.SetTag("user.id", userId);
// nested calls inherit trace context.
```

Tools like Application Insights, Datadog, Jaeger reconstruct the call tree. Without tracing, debugging "the dashboard is slow" requires logging in each downstream and manually correlating.

## Tradeoffs

A gateway and a BFF answer different questions, and conflating them is the usual mistake. Ask who owns the box. A gateway is platform-team infrastructure that every consumer shares, so its policies are auth, rate limiting, and routing. A BFF is owned by the team shipping one client, and its job is response shape. A system with one consumer needs neither; a system with a web app and a mobile app needs the second and probably the first.

The BFF buys latency and bandwidth at the cost of a network hop and one more deployable. Three 50 ms downstream calls fanned out with `Task.WhenAll` cost 50 ms rather than the 150 ms a client pays making them sequentially, and the mobile BFF skips the recommendation service entirely. Against that you have added a service to operate, monitor, and trace. If the client makes one call anyway, the BFF is pure overhead.

Parallel fan-out is where the failure semantics get decided, not just the latency. `Task.WhenAll` throws if any downstream fails, which turns a missing recommendation list into a 503. Wrapping the non-critical calls so they fall back to a default is more code, and it is the difference between a mobile user seeing a dashboard without recommendations and seeing an error screen. Only the user service is genuinely fatal here.

The constraint that keeps a BFF from rotting is that it aggregates and does nothing else. "Get dashboard for user X" belongs in the BFF; "approve loan for user X" belongs in the loan service. Once business logic lands there, every consumer team queues behind one codebase and you have rebuilt the monolith with an extra hop in front of it.

GraphQL replaces N BFFs with one schema, which is the right trade when N keeps growing. It charges you caching, since every query is a distinct shape, and it adds per-field authorisation and DataLoader wiring to avoid N+1. Two or three known clients favour BFFs. A long tail of external consumers you do not control favours a schema.

## Alternatives

1. **GraphQL** (HotChocolate, GraphQL.NET): client-shape responses.
2. **Direct service calls from clients.** Fine for small systems; bad as services multiply.
3. **OData.** REST + queryable; another way to give clients shape control.
4. **Managed gateway only** (APIM, Kong) without BFFs: fine when shapes are uniform.
5. **Service mesh** (Linkerd, Istio): handles cross-cutting at the network layer.

## Follow-up Questions

- A new client (TV app) joins. Add another BFF or extend an existing one?
- The recommendation service is slow (P99 = 2s). Should the BFF wait or skip it? Why?
- Two BFFs use the same downstream service. Should they share a client library? (Yes, consistency, observability.)
- BFFs scale separately from downstreams. What metrics do you care about per BFF?
- Why is mixing BFF responsibilities with API Gateway responsibilities risky?

## Common Mistakes

- **One BFF for all clients.** Defeats the per-client tailoring point.
- **Business logic in the BFF.** The dreaded god service.
- **Sequential fan-out.** Latency adds up.
- **No graceful degradation.** Single downstream failure kills the whole dashboard.
- **BFF skips auth.** Assumed handled "somewhere upstream"; gaps result.
- **Shared BFF code across teams.** Coordination tax; each team blocks the others.
