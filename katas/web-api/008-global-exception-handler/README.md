---
id: web-api/008-global-exception-handler
title: "Build a global exception handler in ASP.NET Core that maps exceptions to RFC 7807 ProblemDetails"
topic: web-api
subtopic: errors
difficulty: mid
companies: []
tags: [exception-handler, problem-details, ihandler, middleware]
estimated_minutes: 20
---

## Problem

A common Junior/Mid interview ask:

> "How do you implement a global exception handler in ASP.NET Core?"

Build one that:

- Catches *any* unhandled exception from controllers / minimal endpoints.
- Maps known exception types (`ResourceNotFoundException`, `ValidationException`, `UnauthorizedAccessException`) to specific status codes.
- Maps everything else to **500** with a safe, generic message: never leaking internal detail.
- Returns the response in **`application/problem+json`** (RFC 7807) so clients can parse it consistently.

## Clarifying Questions

- Are we on .NET 8+ (uses `IExceptionHandler`) or .NET 6/7 (uses `UseExceptionHandler` middleware lambda)?
- Is the API public (must hide internal errors) or internal (developers want full stack traces)?
- Should we log the original exception at this layer, or earlier?
- Are validation errors thrown as exceptions (older style) or returned as `ValidationProblemDetails` directly (newer style)?

## Solution

```csharp
public class GlobalExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken ct)
    {
        var (status, problem) = exception switch
        {
            ResourceNotFoundException nf => (404, new ProblemDetails
            {
                Title = "Not Found", Detail = nf.Message, Status = 404
            }),
            ValidationException ve => (400, CreateValidationProblem(ve)),
            UnauthorizedAccessException => (401, new ProblemDetails
            {
                Title = "Unauthorized", Status = 401
            }),
            _ => (500, new ProblemDetails
            {
                Title = "Internal Server Error",
                Detail = "An unexpected error occurred. Try again later.",
                Status = 500
            })
        };

        httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = "application/problem+json";
        await httpContext.Response.WriteAsJsonAsync(problem, ct);
        return true;
    }
}

// Wire-up:
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
app.UseExceptionHandler();
```

## Walkthrough

### Why a *global* handler, and what `try/catch` per controller misses

Without a global handler:

```csharp
[HttpGet("{id}")]
public async Task<Product> Get(int id)
{
    try { return await _repo.Get(id); }
    catch (KeyNotFoundException) { return NotFound(); }
    catch (Exception ex) { _log.Error(ex); throw; }
}
```

You'd repeat this in every action. Worse, you'd forget, and the unhandled exception would either return raw HTML (dev mode) or leak the stack trace to the client (a security issue). A global handler centralises:

- **Mapping** exception type → HTTP status + body.
- **Logging** with full context.
- **Sanitising** so clients never see internal detail.

### `IExceptionHandler` (.NET 8+) vs `UseExceptionHandler` middleware lambda

.NET 8 introduced `IExceptionHandler`: a strongly-typed, DI-friendly interface. Multiple handlers can be registered; the framework calls them in order until one returns `true` (handled). The kata uses this.

Pre-.NET 8 you'd write:

```csharp
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var ex = context.Features.Get<IExceptionHandlerPathFeature>()?.Error;
    // ... same mapping logic, but inline ...
}));
```

Both work; `IExceptionHandler` is cleaner and more testable.

### Why `ProblemDetails` (RFC 7807)

The IETF defined a standard JSON shape for HTTP error responses:

```json
{
    "type":   "https://example.com/probs/out-of-credit",
    "title":  "You do not have enough credit.",
    "status": 403,
    "detail": "Your current balance is 30, but that costs 50."
}
```

Clients of any language can parse this consistently. `Microsoft.AspNetCore.Mvc.ProblemDetails` is the BCL representation. Use it instead of inventing a custom error envelope per project.

`ValidationProblemDetails` extends it with a per-field error map:

```json
{
    "title": "Validation Failed",
    "status": 400,
    "errors": {
        "id":    ["must be > 1000"],
        "email": ["invalid format", "already registered"]
    }
}
```

### Pattern matching → status mapping

The `switch` expression on `exception` is the cleanest way to express the mapping. Each arm becomes:

```text
exception type    →    (status, problem details)
```

Add new arms when new domain exceptions appear. Keep the wildcard arm (`_ =>`) generic: never include `ex.Message` for unknown errors, that's the leak.

### What the handler must NOT do

- **Never include the stack trace in the response.** The kata's `Unknown_exception_maps_to_500_with_safe_message` test asserts the internal "boom" message doesn't appear in the body.
- **Never return raw exception types.** "InvalidOperationException" tells an attacker your stack.
- **Never rethrow.** The framework already considered the exception unhandled. Rethrowing creates an infinite loop.

What it SHOULD do:

- Log the full exception (with stack trace) at the SERVER side, with a correlation id that's also returned to the client. The client gets the id; support can find the matching log entry.

```csharp
var correlationId = httpContext.TraceIdentifier;
_log.Error(exception, "Unhandled exception for {CorrelationId}", correlationId);
problem.Extensions["correlationId"] = correlationId;
```

### Order of middleware matters

`UseExceptionHandler` should be **near the top** of the pipeline: earlier than authentication, routing, etc. Anything inside it gets caught; anything before it doesn't.

```csharp
app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
```

If `UseExceptionHandler` was after `UseAuthentication`, an exception from the auth middleware itself would bypass it.

### Validation: throw or return?

Two styles for validation errors:

**Style 1: throw `ValidationException` from a service, handler maps to 400.**

```csharp
if (!IsValid(req)) throw new ValidationException(errors);
```

Pro: validation can happen anywhere in the call chain. Con: throwing has cost.

**Style 2: return a `ValidationProblemDetails` directly.**

```csharp
if (!IsValid(req)) return ValidationProblem(modelState);
```

Pro: no exception cost. Con: every layer must propagate a result type.

Both are common. The kata supports style 1 because it's what the question asks about ("global exception handler").

## Tradeoffs

The generic 500 message is a real trade rather than a formality. Anything specific in the body is also available to an attacker: exception type names map your stack, and `ex.Message` leaks connection strings and file paths often enough to matter. Anything you strip is equally unavailable to the support engineer trying to help the user who hit it. A correlation id settles it. Return `TraceIdentifier` in the body, log the full exception under the same id, and the user quotes eight characters that lead straight to the stack trace.

`IExceptionHandler` against the `UseExceptionHandler` lambda is mostly a testability question. The interface takes constructor dependencies, registers in DI, and can be unit-tested by calling `TryHandleAsync` with a fake `HttpContext`. The lambda closes over whatever was in scope at startup and can only be exercised through the pipeline. The chain composes too: register `EfCoreExceptionHandler` ahead of the catch-all and each handler returns `false` to pass the exception along. For a small app the lambda is less ceremony, and that is a legitimate choice.

`ProblemDetails` costs a few more bytes than a hand-rolled error envelope and buys a shape clients already know how to parse. That matters most across teams and languages, where a bespoke `{ "error": "..." }` makes every consumer write its own handling. Verbosity is the whole of the cost.

Pipeline position is load-bearing, not a matter of taste. The handler catches only what is downstream of it, so registering it after `UseAuthentication` lets an exception thrown by authentication itself escape to the default error page. Put it near the top, ahead of everything.

Throwing against returning for validation is the genuine either/or here. Exceptions propagate from any depth without the layers in between knowing anything about them, and they cost real time to throw and catch, which shows up when invalid input is common rather than exceptional. A `Result<T, Error>` return has no throw cost and obliges every intermediate layer to carry the type. A global handler is what makes the throwing style workable; it is not a licence to use exceptions as ordinary control flow.

## Alternatives

1. **`UseDeveloperExceptionPage`**: full HTML page with stack trace. Use only in development; never in prod.
2. **Result pattern (no throw)**: return `Result<T, Error>` from services; controllers map to status codes. Different paradigm; common in domain-driven projects.
3. **Filter attribute** (`[ApiExceptionFilter]`): older MVC pattern. Still works; `IExceptionHandler` is the modern path.
4. **gRPC / RPC frameworks.** Define error types in proto/contract; serialised consistently across languages.

## Follow-up Questions

- A new exception type is added in a downstream service. Where do you map it: in the new service or the API?
- What happens if `TryHandleAsync` itself throws? (The framework re-raises and tries the next handler; if none, it returns a default 500.)
- How do you correlate a 500 response with the server-side log entry?
- An async streaming endpoint (Server-Sent Events) throws midway. Can the handler still rewrite the response? (No, headers already sent. The connection drops.)
- Should validation errors come from this handler, or from `[ApiController]`'s built-in 400 response?

## Common Mistakes

- Returning the raw exception message for all errors: leaks internal detail.
- Putting `UseExceptionHandler` at the bottom of the middleware pipeline: earlier middleware exceptions escape.
- Forgetting `app.UseExceptionHandler()` even though `AddExceptionHandler<...>` is registered: handler never runs.
- Returning HTML from the handler: clients expecting JSON can't parse.
- Catching exceptions in the handler itself and silently swallowing: the framework's safety net is gone.
- No correlation id: support can't trace a user's failed request to a log entry.
