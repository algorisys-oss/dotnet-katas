---
id: web-api/002-di-lifetimes-captive
title: "Why is the same DbContext being shared across concurrent requests — and how does ASP.NET Core try to stop you?"
topic: web-api
subtopic: dependency-injection
difficulty: senior
companies: [Microsoft, Amazon, Razorpay]
tags: [di, lifetimes, scoped, singleton, captive, ef-core]
estimated_minutes: 30
---

## Problem

Startup code:

```csharp
services.AddSingleton<IUserCache, UserCache>();
services.AddDbContext<AppDb>();           // default: Scoped
// UserCache depends on AppDb:
public sealed class UserCache(AppDb db) : IUserCache { ... }
```

Under load, you get `InvalidOperationException: A second operation was started on this context instance before a previous operation completed.` Sometimes you get corrupted query results. Sometimes nothing visible is wrong, for months.

1. Name the bug. What is the DI container trying to tell you by throwing `InvalidOperationException` at startup (when `ValidateOnBuild` + `ValidateScopes` is on)?
2. Give three ways to fix it. Order them by real-world preference.
3. Why is `AddDbContext` scoped by default, not transient?
4. Explain why the same bug with `HttpClient` instead of `AppDb` would usually *not* corrupt anything but still deserves a fix.

## Clarifying Questions

- Is `ValidateScopes` enabled on the host? (Default: true in Development, false in Production.)
- Is the app running the default validation on build (`ValidateOnBuild`)? If yes, the startup exception makes the bug hard to miss.
- Are we in a long-running background service (IHostedService)? (Background services resolve a root-scope, so Scoped deps there break too.)

## Solution

```csharp
services.AddDbContext<AppDb>();                    // scoped
services.AddScoped<IUserCache, UserCache>();       // keep it scoped — one per request

// If UserCache MUST be singleton, inject a factory:
services.AddSingleton<IUserCache>(sp => new UserCache(sp.GetRequiredService<IDbContextFactory<AppDb>>()));
services.AddDbContextFactory<AppDb>();             // factory is singleton; create/dispose per operation

// Inside UserCache:
private readonly IDbContextFactory<AppDb> _factory;
public async Task<User?> GetAsync(int id)
{
    await using var db = await _factory.CreateDbContextAsync();
    return await db.Users.FindAsync(id);
}
```

## Walkthrough

Three lifetimes, three contracts.

| Lifetime    | One instance per...         | Who owns disposal               |
| ----------- | --------------------------- | ------------------------------- |
| Singleton   | `IServiceProvider` root     | The application container       |
| Scoped      | Scope (request in web apps) | The scope                       |
| Transient   | Resolution                  | Parent scope that resolved it   |

A **captive dependency** is a consumer with a longer lifetime than its dependency. Singleton captures Scoped means the Scoped instance lives as long as the Singleton — forever — while the container thinks it can dispose the Scoped at end-of-request. Result: the same `AppDb` serves all requests forever. `DbContext` is explicitly not thread-safe and relies on scope == request to keep each pipeline isolated.

```text
Request 1 scope             Request 2 scope            Request 3 scope
     │                           │                          │
     ▼                           ▼                          ▼
  resolve IUserCache  ──────►  SAME instance  ──────►  SAME instance
                                 │
                                 ▼
                           captured AppDb (from request 1)
                                 │
                                 ▼
                       in-flight query for request 2 steps on
                       state from request 1 → EF throws or
                       returns garbage
```

**`ValidateScopes`** (`builder.Host.UseDefaultServiceProvider(o => o.ValidateScopes = true)`, on by default in Development) makes the container throw at resolution time when a scoped service is resolved from the root scope or captured by a singleton. It turns a dormant race into a startup crash. Turn it on in all environments — there's no cost at steady state.

**`ValidateOnBuild`** walks every registration at startup and tries to build each, catching captive dependencies and missing registrations up front. Recommended.

**Why AddDbContext is Scoped.** DbContext carries a change tracker, an active SQL connection pool handle, and lazy-loading state. Two concurrent operations on the same instance corrupt the tracker. Scoped == one per request lines up with the one-connection-per-request model most apps want. Transient would allocate a DbContext per injection site inside the same request (you often have 3-4), wasting change-tracker memory and complicating unit-of-work. Singleton corrupts everything, as above.

**HttpClient bug.** Captive `HttpClient` is a different story: `HttpClient` is *supposed* to be long-lived (socket pooling). Holding one forever in a singleton is conventional wisdom — but it breaks DNS refresh and chokes on connection reuse problems. The modern fix is `IHttpClientFactory` (singleton factory that owns a rotating pool of `HttpMessageHandler`s), and inject `HttpClient` transiently via `AddHttpClient<T>`.

## Tradeoffs

- **`IDbContextFactory<T>`** is the cleanest escape hatch for singletons that *must* touch the DB. It's itself singleton; each `CreateDbContextAsync` makes a short-lived instance you control and `await using`.
- **Scoped-by-default for your code.** Unless a service is truly stateless (utility formatter, configuration) and benefits from singleton caching, start with Scoped. Singleton introduces testability and captive-dep hazards; Transient encourages hidden stateful-ness that should be explicit.
- **`IOptionsSnapshot<T>` is scoped; `IOptions<T>` is singleton; `IOptionsMonitor<T>` is singleton with change notifications.** Picking the wrong one silently works until someone expects per-request reconfiguration. Match the lifetime to your refresh semantics.
- **Explicit `IServiceScopeFactory` in a singleton** — resolve `IServiceScopeFactory`, create a scope inside a method, resolve whatever you need. Works; but now the singleton is doing the scope owner's job. Prefer factory pattern for DB contexts and options pattern for config.

## Alternatives

1. **Change UserCache to Scoped.** Simplest fix. The name "cache" may suggest long-lived, but if the cache only exists to amortise queries within a request, Scoped is correct.
2. **Move the cache state to a singleton store + keep DB access scoped.** `CacheStore` (singleton, threadsafe `ConcurrentDictionary`) + `UserCacheLookup` (scoped, takes `CacheStore` and `AppDb`). Clearly separates shared state from per-request DB work.
3. **Inject `IServiceScopeFactory` in the singleton** and open a scope per operation. Functional, but buried-scope usage is a code smell. Do this in frameworks, not applications.
4. **Turn DbContext into a Singleton with `DbContextPool`.** No — `DbContextPool` pools the *context instances*, but the pool is plumbed behind `AddDbContext`/`AddDbContextPool`, which is still scoped to the request. Don't DIY this.

## Follow-up Questions

- `AddDbContextPool<T>` vs `AddDbContext<T>`: what changes at allocation time and at reset time? Why isn't it the default?
- Walk through `IHostedService` that needs a DbContext. Why does the naive version break at resolve?
- What's the lifetime of `IHttpContextAccessor` and how does it work across awaits?
- You have a `Scoped` logger decorator that adds request-id to every log. How do you make it available to a background service that has no request?
- Prove captive dependency with `ValidateScopes = false`: sketch the exact failure you'd see in prod.

## Common Mistakes

- Making a cache singleton "for perf" without checking what's injected into it.
- Using the root `IServiceProvider` in a singleton to `GetService<Scoped>()` — returns the root-scoped (singleton-ish) instance. This is the exact failure mode `ValidateScopes` catches.
- `await using var scope = _sp.CreateAsyncScope();` inside a long-running loop without disposing each iteration — scopes accumulate, scoped DbContexts accumulate, OutOfMemory in hours.
- Registering the same concrete class under two interfaces and expecting one shared instance. DI resolves each interface to its own instance unless you forward with `services.AddScoped<IOne, Impl>(); services.AddScoped<ITwo>(sp => sp.GetRequiredService<Impl>());`.
- Assuming `Transient` fixes threading issues. It doesn't — transient instances share any state their constructor parameters share.
