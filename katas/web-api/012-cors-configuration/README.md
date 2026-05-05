---
id: web-api/012-cors-configuration
title: "Configure CORS in ASP.NET Core — without accidentally opening it to the world"
topic: web-api
subtopic: security
difficulty: mid
companies: []
tags: [cors, security, middleware, preflight]
estimated_minutes: 18
---

## Problem

Mid-Senior interview question:

> "What is CORS, why does it exist, and how do you configure it securely in a .NET API?"

Build:

- A **production-style** policy: explicit origins, methods, headers; allows credentials.
- A **permissive** policy for development.
- Per-endpoint policy selection via `RequireCors`.

Explain why a wide-open policy in production is dangerous, and what the **preflight request** actually does.

## Clarifying Questions

- Is the API public or private (consumed by your own SPA)?
- Do requests carry credentials (cookies, Authorization header)? Affects whether `AllowCredentials` is needed.
- Are the consuming origins known up front, or dynamic? (Wildcard subdomains need `SetIsOriginAllowed`.)
- Is this behind a CDN / API gateway that might handle CORS already?

## Solution

```csharp
public static void Configure(IServiceCollection services)
{
    services.AddCors(options =>
    {
        // Production policy: locked down.
        options.AddPolicy("AllowFrontend", policy =>
            policy.WithOrigins("https://app.example.com", "https://admin.example.com")
                  .WithMethods("GET", "POST", "PUT", "DELETE")
                  .WithHeaders("Authorization", "Content-Type", "X-Trace-Id")
                  .AllowCredentials());

        // Dev / public-read endpoint: wide open. Cannot combine with AllowCredentials.
        options.AddPolicy("AllowAnything", policy =>
            policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
    });
}

public static void MapEndpoints(IEndpointRouteBuilder app)
{
    app.MapGet("/public", ...).RequireCors("AllowAnything");
    app.MapPost("/private", ...).RequireCors("AllowFrontend");
}
```

## Walkthrough

### What CORS is and why it exists

CORS = **Cross-Origin Resource Sharing**. It's a browser security mechanism that controls when JavaScript at one origin (`https://app.example.com`) can talk to an API at another origin (`https://api.example.com`).

By default, browsers block cross-origin requests for security: a malicious site shouldn't be able to JS-call your bank's API using your existing cookies. The **same-origin policy** is the default; CORS is the explicit opt-in for "yes, this other origin is allowed".

**The browser enforces CORS, not the server.** The server just adds response headers like `Access-Control-Allow-Origin: https://app.example.com`. The browser reads those headers and decides whether to expose the response to the calling JavaScript.

If the server doesn't add those headers, the browser blocks the response from the JS code. (The server-side request actually succeeded; the browser just refuses to show it to the page.)

### The preflight request

For "non-simple" requests (any with `Authorization`, `Content-Type: application/json`, `PUT`, `DELETE`, custom headers, etc.), the browser first sends an `OPTIONS` request to ask:

```
OPTIONS /api/orders
Origin: https://app.example.com
Access-Control-Request-Method: POST
Access-Control-Request-Headers: Authorization, Content-Type
```

The server responds:

```
HTTP/1.1 204
Access-Control-Allow-Origin: https://app.example.com
Access-Control-Allow-Methods: POST, GET
Access-Control-Allow-Headers: Authorization, Content-Type
Access-Control-Max-Age: 600        ← cache the preflight for 10 minutes
```

If the response approves the requested method + headers + origin, the browser sends the actual request. Otherwise it blocks before even sending it.

ASP.NET Core's CORS middleware handles preflight automatically when you've registered a policy.

### `WithOrigins` vs `AllowAnyOrigin`

```csharp
.WithOrigins("https://app.example.com")        // explicit allowlist — preferred
.AllowAnyOrigin()                                // wildcard — wide open
```

`AllowAnyOrigin` echoes back `Access-Control-Allow-Origin: *`. Nothing wrong with it for purely public read endpoints (open data, marketing site analytics). Dangerous when the endpoint has any authenticated state.

### The `AllowCredentials` constraint

When the request includes credentials (cookies, `Authorization` header, TLS client certs):

```javascript
fetch('https://api.example.com/me', { credentials: 'include' })
```

…the browser requires the server to:

1. Echo the **specific** origin in `Access-Control-Allow-Origin` (not `*`).
2. Set `Access-Control-Allow-Credentials: true`.

So **`AllowAnyOrigin` + `AllowCredentials` is a contradiction** — ASP.NET Core throws at startup. You must use `WithOrigins(...)` or `SetIsOriginAllowed(predicate)`.

```csharp
// Allow any subdomain of example.com
policy.SetIsOriginAllowed(o => new Uri(o).Host.EndsWith(".example.com"))
      .AllowCredentials()
      .AllowAnyHeader().AllowAnyMethod();
```

### `WithHeaders` and `WithMethods`

If the SPA only ever calls `GET`/`POST` and sends `Content-Type` and `Authorization`, list exactly those:

```csharp
.WithMethods("GET", "POST")
.WithHeaders("Content-Type", "Authorization")
```

Tighter than `AllowAnyHeader/AllowAnyMethod`. Defends against CSRF-adjacent attacks where a malicious origin tries to invoke `PUT` / `DELETE` you didn't intend to expose.

### Middleware order — `UseCors` placement matters

```csharp
app.UseRouting();
app.UseCors();              // ← AFTER UseRouting, BEFORE UseAuth/UseAuthZ
app.UseAuthentication();
app.UseAuthorization();
app.MapEndpoints();
```

CORS must run **after** `UseRouting` (so the matched endpoint's policy is known) and **before** `UseAuthentication` (so preflight requests don't require auth).

A common bug: putting `UseCors` after `UseAuthorization`. Preflight `OPTIONS` requests then get rejected as "401 Unauthorized" because they don't carry credentials, and the browser blocks the actual request.

### Per-endpoint policies — `RequireCors` and `[EnableCors]`

Map a specific policy to specific endpoints:

```csharp
app.MapPost("/private", ...).RequireCors("AllowFrontend");
app.MapGet("/public", ...).RequireCors("AllowAnything");
```

For controllers: `[EnableCors("AllowFrontend")]` on the action or class. `[DisableCors]` to opt out where the global policy is too permissive.

### What CORS does NOT protect

- **Server-to-server calls.** CORS is a browser concept. `curl`, Postman, server backends, mobile apps — none of them enforce CORS.
- **CSRF.** CORS isn't a CSRF defence; same-origin browsers can still POST cookies via forms. Use anti-forgery tokens.
- **Authorization.** Allowing an origin doesn't grant the user permission. Auth still gates the actual operation.

### Common production setup

```csharp
// Production
options.AddDefaultPolicy(policy =>
    policy.WithOrigins(builder.Configuration["AllowedOrigins"]?.Split(',') ?? Array.Empty<string>())
          .AllowAnyMethod()
          .AllowAnyHeader()
          .AllowCredentials()
          .SetPreflightMaxAge(TimeSpan.FromMinutes(30)));

app.UseCors();
```

Origins from config (`appsettings.Production.json`), preflight cached 30 minutes (reduces OPTIONS chatter), no per-endpoint customisation.

## Tradeoffs

- **Explicit origins beat wildcards** for any authenticated endpoint.
- **Per-endpoint policies** add flexibility but increase complexity. Default policy + a few overrides is usually right.
- **Wildcards are fine for fully-public read endpoints** (RSS feeds, marketing data).
- **Set `Access-Control-Max-Age`** to reduce preflight chatter — but not too long (changes propagate slowly).
- **Don't rely on CORS for security.** It's a defence-in-depth layer, not the boundary.

## Alternatives

1. **API Gateway / Reverse Proxy** (Cloudflare, Azure Front Door, Kong) — configure CORS at the edge. Right when the same policy applies to many backends.
2. **`Same-Origin` deployment** — host the SPA and API on the same origin. CORS becomes irrelevant. Common pattern for monolithic Blazor / Razor Pages apps.
3. **`SameSite=Strict` cookies** — limits cross-origin cookie transmission. Complementary to CORS.
4. **Anti-forgery tokens** — defends against CSRF; complementary, not a substitute.

## Follow-up Questions

- Why does `AllowAnyOrigin().AllowCredentials()` throw at startup?
- The browser sends a preflight for `Content-Type: application/json` but not for `Content-Type: application/x-www-form-urlencoded`. Why?
- Your dev origin is `http://localhost:3000` but production is `https://app.example.com`. How do you handle both?
- A subdomain takeover gets `attacker.example.com`. Does `SetIsOriginAllowed(o => o.EndsWith(".example.com"))` save you?
- Why does CORS not protect server-to-server calls?

## Common Mistakes

- `AllowAnyOrigin().AllowCredentials()` — startup crash; can't combine.
- `app.UseCors()` placed after `UseAuthorization` — preflight 401s.
- Forgetting to map a policy on routes — middleware does nothing.
- Wildcards on authenticated endpoints — opens to any malicious site.
- Missing `Access-Control-Max-Age` — every action sends a preflight; chatty.
- Confusing CORS with CSRF — they solve different problems.
