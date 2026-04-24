---
id: web-api/001-middleware-ordering
title: "In what order should these ASP.NET Core middleware be registered, and why?"
topic: web-api
subtopic: middleware
difficulty: mid
companies: [Microsoft, Razorpay, Swiggy]
tags: [middleware, pipeline, auth, routing, exception-handling]
estimated_minutes: 25
---

## Problem

An interviewer shows you a `Program.cs` fragment from a real codebase:

```csharp
var app = builder.Build();

app.UseAuthorization();
app.UseAuthentication();
app.UseRouting();
app.UseEndpoints(e => e.MapControllers());
app.UseExceptionHandler("/error");
app.UseStaticFiles();

app.Run();
```

1. List every ordering bug in this pipeline.
2. Give the correct order. Justify each move in one line.
3. If CORS and Response Compression were also present, where would they go?
4. What exactly happens at runtime if `UseAuthentication` runs *after* `UseAuthorization`?

## Clarifying Questions

- Which ASP.NET Core version? (The `UseRouting`/`UseEndpoints` split vs. "top-level route registration" story differs between 3.1 and 6+.)
- Is this hosting in-process or as a reverse-proxy guest (so are headers / forwarded-headers already trusted)?
- Is there a health-check endpoint that must short-circuit above auth?

## Solution

Correct order for the pipeline above (and common extras):

```csharp
var app = builder.Build();

app.UseExceptionHandler("/error");   // 1. outermost — catches everything below
app.UseHsts();                        //    (prod only) before redirect
app.UseHttpsRedirection();            // 2. redirect before doing any work
app.UseStaticFiles();                 // 3. short-circuit static assets before routing
app.UseRouting();                     // 4. match endpoint, populate HttpContext features
app.UseCors("default");               // 5. after routing so CORS policy can be per-endpoint
app.UseResponseCompression();         //    (optional) after routing
app.UseAuthentication();              // 6. who is the caller?
app.UseAuthorization();               // 7. may they access the matched endpoint?
app.MapControllers();                 // 8. terminal — executes the endpoint

app.Run();
```

Bugs in the original:

| # | Bug | Why it matters |
| --- | --- | --- |
| 1 | `UseAuthorization` before `UseAuthentication` | Authorization checks `HttpContext.User`; without authentication having populated it, every user looks anonymous. |
| 2 | `UseRouting` after `UseAuthorization` | Endpoint isn't matched yet, so per-endpoint `[Authorize(Policy="...")]` metadata isn't visible to authorization. |
| 3 | `UseExceptionHandler` at the *bottom* | It only catches exceptions from middleware registered *after* it. It must be first. |
| 4 | `UseStaticFiles` after routing | Static files never short-circuit; every `.css` request pays the full routing / auth cost. |

## Walkthrough

The pipeline is a linked list of delegates. Each call to `app.UseX()` wraps the `next` delegate the one *above* it provided. Request travels **top → bottom**, response travels **bottom → top**. So:

```text
   Request
     │
     ▼
 [ExceptionHandler]    ← catches anything below that throws
     │
 [HttpsRedirection]
     │
 [StaticFiles]         ← if match, writes response and stops. Never hits routing.
     │
 [Routing]             ← sets HttpContext.GetEndpoint()
     │
 [Cors / Compression]  ← per-endpoint metadata available now
     │
 [Authentication]      ← populates HttpContext.User
     │
 [Authorization]       ← reads HttpContext.User + endpoint [Authorize] metadata
     │
 [MapControllers]      ← TERMINAL — runs the action
     │
     ▼
   Response
```

**Authentication vs Authorization.** `UseAuthentication` inspects the request (cookie, bearer token, scheme) and sets `HttpContext.User` to a populated `ClaimsPrincipal`. `UseAuthorization` then checks that principal against the matched endpoint's `[Authorize]` / policy metadata. If you swap them, the user is still anonymous when the policy check runs — every request gets 401'd or, worse, passes an anonymous check.

**Why `UseRouting` must come before auth.** The endpoint-matching middleware writes the matched `Endpoint` onto `HttpContext`. Authorization reads that endpoint's `IAuthorizeData` metadata (everything the `[Authorize(Policy = "Admin")]` attributes put there). If routing runs *after* authorization, the endpoint hasn't been matched yet, metadata is null, and authorization falls back to a global default — either "allow all" or "deny all" depending on your setup.

**Why exception handler is outermost.** It's a try/catch around `await next()`. Exceptions thrown by middleware registered *before* it bubble up and kill the request with a generic 500 — no branded error page, no logging inside the handler.

**Why static files come before routing.** `UseStaticFiles` matches the request path against the filesystem; on hit, it writes the file and does *not* call `next`. Placing it above routing means `/favicon.ico` never allocates an `EndpointMetadataCollection` or runs auth.

## Tradeoffs

- **Global `UseAuthorization` vs. per-endpoint `[Authorize]` only.** Calling `UseAuthorization` in the pipeline means the authorization middleware runs on every request, but it only *enforces* where endpoint metadata requires it. The cost is tiny; the benefit is fallback-policy support and a single enforcement point. Default: always call it.
- **CORS position.** Before 3.0, `UseCors` had to be *before* routing. From 3.0+, place it *after* routing so per-endpoint `[EnableCors("policy")]` metadata is visible. Exception: if you disable endpoint routing entirely, you're back to "before everything dynamic".
- **StaticFiles before routing vs after.** Static-files-after-routing lets you add endpoint-routing metadata to file responses (e.g., CORS per-endpoint), but costs pipeline traversal for every asset. For asset-heavy sites, keep it before routing.

## Alternatives

1. **Short-circuit with `MapWhen` / `UseWhen`.** Branch the pipeline for `/health` so health checks bypass auth, exception handler, compression, etc. Cheap and tests green without holding open a DB connection.
2. **Reverse-proxy terminates TLS + auth.** If a gateway (YARP, Envoy, API Management) handles auth, you remove `UseAuthentication` / `UseAuthorization` from the app and trust a forwarded identity header. Simplifies app, moves trust boundary outward.
3. **Endpoint filters (minimal APIs) over middleware.** In .NET 7+ you can express per-endpoint concerns (rate limiting, idempotency keys, request validation) as `AddEndpointFilter(...)`. They run inside routing → auth, and can be added/removed without touching global pipeline.

## Follow-up Questions

- Where should `UseResponseCaching` go, and why must the cache key be built after routing?
- You add `UseForwardedHeaders` to trust `X-Forwarded-For`. Where does it go, and why?
- If `UseAuthentication` throws, does `UseExceptionHandler` catch it? Prove it from the pipeline shape.
- How do you add a middleware that should run on *every* response, including exceptions and 404s?

## Common Mistakes

- Registering `UseExceptionHandler` at the bottom — silently broken for production error pages.
- Putting `UseCors` before `UseRouting` in .NET 6+ and wondering why per-endpoint CORS attributes are ignored.
- Calling `UseStaticFiles` twice, once before and once after routing, because someone copy-pasted examples from different eras.
- Assuming `app.UseAuthorization()` is optional because "I'll rely on `[Authorize]`". The attribute does nothing without the middleware.
- Thinking middleware registered after `app.MapControllers()` runs after the controller. It does not — anything after the terminal call is unreachable on matched routes.
