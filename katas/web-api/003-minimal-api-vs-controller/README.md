---
id: web-api/003-minimal-api-vs-controller
title: "When do Minimal APIs stop being minimal? Give a real-world split"
topic: web-api
subtopic: endpoints
difficulty: mid
companies: [Razorpay, Swiggy, Microsoft]
tags: [minimal-api, controllers, endpoint-filters, model-binding]
estimated_minutes: 25
---

## Problem

Interviewer: *"Your team is standardising on .NET 9. Half the code is old MVC controllers, half is minimal APIs. Pick one, or tell me how you'd split. Justify on testability, request pipeline, filters, model binding, OpenAPI, and perf."*

1. What's the actual difference at runtime between a controller action and a minimal-API delegate?
2. What do controllers still give you that minimal APIs don't?
3. What does a minimal-API ship of 40 endpoints look like when it gets out of hand? How do you structure it?
4. Which pattern wins for a high-RPS public API? Why?

## Clarifying Questions

- Size of the surface? (5 endpoints vs 500 changes the answer.)
- Is there a shared filter stack (auth, rate-limit, validation) that every route needs?
- Do we need action-result content negotiation (XML + JSON + ProblemDetails) or is JSON-only fine?
- Does the team have existing MVC expertise, or are they coming from Node/Go?

## Solution

**Rule of thumb.** Use **Minimal APIs** by default for new surface. Use **Controllers** when you specifically need one of: `[ApiController]` convention bundle, filter attributes on a whole class of actions, `IActionResult` content negotiation across formats, model-level validation via `ModelState`, or parity with a legacy MVC shape.

**Organise minimal APIs** by splitting into `MapUsersApi`, `MapOrdersApi`, etc., each an extension method that calls `.MapGroup("/users")` and adds endpoints + filters:

```csharp
// Program.cs
app.MapUsersApi();
app.MapOrdersApi();

// UsersApi.cs
public static class UsersApi
{
    public static RouteGroupBuilder MapUsersApi(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/users")
            .WithTags("Users")
            .RequireAuthorization()
            .AddEndpointFilter<ValidationFilter>();

        g.MapGet("/{id:int}", GetById).WithName("GetUser").Produces<UserDto>();
        g.MapPost("/", Create).Accepts<CreateUserDto>("application/json").Produces(201);
        return g;
    }

    private static async Task<Results<Ok<UserDto>, NotFound>> GetById(int id, UserService svc)
        => await svc.GetAsync(id) is { } user ? TypedResults.Ok(user) : TypedResults.NotFound();

    private static async Task<Created<UserDto>> Create(CreateUserDto dto, UserService svc)
    {
        var user = await svc.CreateAsync(dto);
        return TypedResults.Created($"/users/{user.Id}", user);
    }
}
```

**When to break out a controller:** uploads with `IFormFile` + anti-forgery + cookie auth + server-rendered MVC views mixed in. Minimal APIs can do all of these now, but the MVC convention bundle is less noise when you need the whole stack.

## Walkthrough

Both routes end up in the same place at runtime: `EndpointDataSource` → `RouteEndpoint` → `RequestDelegate`. The difference is *how the delegate is built*.

**Controllers.** At startup, MVC walks types deriving from `ControllerBase`, reflects over action methods, builds a per-action `ControllerActionDescriptor`, and composes a `RequestDelegate` via the MVC invoker. The invoker runs filters (auth → resource → action → exception → result), binds the model via `ModelBinder`s, invokes the method, wraps the return as an `IActionResult`, writes the response.

**Minimal APIs.** The delegate you pass to `MapGet("/x", handler)` is inspected at startup by `RequestDelegateFactory`. It generates a **specialised `RequestDelegate`** that binds each parameter from a source (`[FromRoute]`/`[FromQuery]`/`[FromBody]`/DI) and invokes your delegate. No reflection at runtime on the hot path — the binding code is compiled up-front using `Expression` trees. In .NET 8+ with AOT, it's source-generated.

```text
Controller action request:
  pipeline → MVC invoker → filter pipeline → model binder → action method → IActionResult → ObjectResult writer
Minimal API request:
  pipeline → generated RequestDelegate → bind parameters → your Func → IResult.ExecuteAsync
```

**Perf.** Minimal APIs shave 10-20% off simple request throughput vs MVC on benchmarks, mainly because there's no filter-pipeline overhead unless you add filters, no model-state tracking, and `TypedResults<T1, T2>` unions statically pick the writer.

**OpenAPI.** Minimal APIs produce accurate OpenAPI via `WithOpenApi()` and `Produces<T>()`. MVC produces it via `Microsoft.AspNetCore.OpenApi` or Swashbuckle scanning attributes. Both work; minimal is more explicit.

**Model validation.** Controllers run `ModelState` validation as part of `[ApiController]`. Minimal APIs do not — you need to add a filter (`AddEndpointFilter`) or use a library like FluentValidation wired as a filter. That's usually seen as a downside; treat it as a feature for fine-grained control.

**Action results vs `IResult`.** `IActionResult` knows content negotiation, status-code-only shorthand, view results, etc. `IResult` is smaller, single-format-at-a-time, statically typed via `TypedResults`. For pure JSON APIs the smaller surface is a win; for HTML / XML / multi-format APIs MVC's is still stronger.

**Filter story.** Controllers: `IActionFilter`, `IResourceFilter`, `IExceptionFilter`, applied per-controller / per-action / globally via attributes or convention. Minimal APIs: `IEndpointFilter`, applied per-endpoint or per-`MapGroup`, a single interface with `InvokeAsync(context, next)`. Equivalent semantics for most needs; MVC filters are richer but more places to learn.

## Tradeoffs

- **Small surface + JSON-only + high RPS → Minimal APIs.** Simpler, faster, better AOT story.
- **Rich convention-based stack + multi-format + server-rendered pages mixed in → Controllers.** The MVC opinion pays off once the surface is wide.
- **Testability.** Both are testable — MVC with `WebApplicationFactory<TProgram>`, minimal APIs the same. Minimal APIs are easier to test as plain functions because the handler is just a delegate with dependencies; you can call it directly in a unit test.
- **Discoverability.** Controllers cluster related actions in one file, one namespace. A 200-endpoint minimal API project needs discipline (`MapUsersApi`, `MapOrdersApi`) or it becomes spaghetti.

## Alternatives

1. **gRPC** for internal service-to-service. Same pipeline, different framing. Wins on streaming + typed contracts; loses on browser compatibility.
2. **Carter** (community framework) for a module-based minimal API experience with conventions closer to Nancy. Fine, but now you're bound to a third party.
3. **ASP.NET Core in AOT mode + source-generated routing.** For container-launched tiny services, AOT cuts cold start to <100 ms. Minimal APIs are the natural fit; controllers work but with more reflection trimming hurdles.

## Follow-up Questions

- How do endpoint filters compose? Demonstrate `AddEndpointFilter<A>().AddEndpointFilter<B>()` ordering.
- `TypedResults<Ok<User>, NotFound>` vs `Results<Ok, NotFound>`: what's the OpenAPI difference?
- Where do route constraints (`{id:int}`) live in each model at runtime?
- Show how you'd add cross-cutting authz + tenant scoping to every endpoint under `/api/v2`.
- Why does the `[ApiController]` attribute on a controller change 400-response behaviour but the default minimal-API pipeline does not?

## Common Mistakes

- Writing 500 endpoints in one `Program.cs`. Split into `MapGroup` extensions by feature area from day one.
- Using `IActionResult` in minimal APIs. The return type `IResult` (and `TypedResults`) is not the same; don't reach for MVC's types.
- Assuming minimal APIs "can't do auth". They can — `RequireAuthorization()` on a group or endpoint is the same policy mechanism.
- Leaving `[ApiController]` off a controller "to keep it simple" — now 400s come back as HTML, model binding is less strict, and OpenAPI misses metadata. Prefer adding the attribute.
- Benchmarking "Minimal API faster than MVC" with a single `MapGet("/", () => "ok")` and concluding it's universally faster. The gap narrows once real filters, validation, and logging are added.
