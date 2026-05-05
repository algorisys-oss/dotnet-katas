---
id: web-api/015-rest-verbs-status-codes
title: "REST verbs and status codes — designing a product API the way HTTP intended"
topic: web-api
subtopic: api-design
difficulty: junior
companies: []
tags: [rest, http-verbs, status-codes, idempotency, api-design]
estimated_minutes: 18
---

## Problem

Beginner / Junior interview question:

> "Explain GET, POST, PUT, and DELETE using a product API. If a request body is invalid, how should your API respond?"

Build a `/products` API that uses each verb correctly, returns the right status codes, and validates input properly. Then answer:

- Which verbs are **idempotent**? Why does it matter?
- When should you return **201 vs 200 vs 204**?
- What does the **`Location` header** on a POST response do?
- What's the difference between **PUT and PATCH**?

## Clarifying Questions

- Are clients well-behaved, or do you need to defend against retries / replays?
- Is this a public API (consumed by unknown clients) or internal?
- Are there nested resources (`/products/{id}/reviews`)?
- Is the API expected to be HATEOAS, or is plain JSON fine?

## Solution

```csharp
// GET — read; safe and idempotent.
app.MapGet("/products/{id:int}", (int id, ProductStore store) =>
{
    var p = store.Get(id);
    return p is null ? Results.NotFound() : Results.Ok(p);
});

// POST — create. Returns 201 Created with Location header. NOT idempotent.
app.MapPost("/products", (ProductCreate dto, ProductStore store) =>
{
    if (string.IsNullOrWhiteSpace(dto.Name)) return Results.ValidationProblem(...);
    var created = store.Add(dto);
    return Results.Created($"/products/{created.Id}", created);
});

// PUT — full replace. Idempotent.
app.MapPut("/products/{id:int}", (int id, ProductUpdate dto, ProductStore store) =>
    store.Replace(id, dto) ? Results.Ok(store.Get(id)) : Results.NotFound());

// PATCH — partial update.
app.MapPatch("/products/{id:int}", (int id, ProductPatch dto, ProductStore store) =>
    store.Patch(id, dto) ? Results.Ok(store.Get(id)) : Results.NotFound());

// DELETE — remove. Idempotent.
app.MapDelete("/products/{id:int}", (int id, ProductStore store) =>
    store.Delete(id) ? Results.NoContent() : Results.NotFound());
```

## Walkthrough

### Each verb's contract

| Verb | What it does | Idempotent? | Safe? | Typical success codes |
|---|---|---|---|---|
| GET | Read | Yes | Yes (no state change) | 200 |
| HEAD | GET without body | Yes | Yes | 200, 204 |
| POST | Create new resource | **No** | No | 201, 200 |
| PUT | Replace full resource | Yes | No | 200, 204 |
| PATCH | Partial update | Yes (for same body) | No | 200, 204 |
| DELETE | Remove | Yes | No | 200, 204 |

**Idempotent** = calling the operation N times has the same effect as calling it once. Critical for safe retries: a client whose connection drops can retry an idempotent request without worrying about double-creating.

**Safe** = the request doesn't change server state. GET, HEAD, OPTIONS are safe. Browsers, caches, and proxies aggressively retry safe requests.

### Why POST is not idempotent

```
POST /products  body: {name: "Phone"}    → creates product 42
POST /products  body: {name: "Phone"}    → creates product 43 (different ID!)
```

Same request, different resources. If the client retries on a flaky network, you get two products. This is why **idempotency keys** matter for POST endpoints (see `web-api/009-rate-limiting-idempotency`).

### Why PUT is idempotent

```
PUT /products/42  body: {name: "Phone", price: 50000}    → product 42 has those values
PUT /products/42  body: {name: "Phone", price: 50000}    → still has those values
```

Sending the same body N times leaves the resource in the same state. Even if the client retries, the final state is deterministic.

### Status code map

```text
2xx — Success
  200 OK            — read, partial update, replace
  201 Created       — POST that created a resource (must include Location header)
  202 Accepted      — request accepted for async processing
  204 No Content    — successful, no body to return (DELETE, PUT)

4xx — Client error (the client did something wrong)
  400 Bad Request   — body doesn't parse, validation failed
  401 Unauthorized  — no/invalid auth token
  403 Forbidden     — auth OK but caller lacks permission
  404 Not Found     — resource doesn't exist
  409 Conflict      — would violate state (duplicate, version mismatch)
  422 Unprocessable — semantically invalid (validation errors typically here, sometimes 400)
  429 Too Many Requests — rate limit hit

5xx — Server error
  500 Internal Server Error — bug
  502 Bad Gateway   — upstream failed
  503 Service Unavailable — overloaded / maintenance
  504 Gateway Timeout — upstream timeout
```

### The Location header on POST

When POST creates a resource, return `201 Created` with `Location: /products/{id}` pointing to the new resource's URL. Clients can:

- Follow the Location to read what was created.
- Cache the URL for future references.
- Use HATEOAS-style navigation.

```csharp
return Results.Created($"/products/{created.Id}", created);
```

`Results.Created` adds the Location header automatically. Failing to include it makes clients work harder ("how do I get the new ID?").

### PUT vs PATCH — the canonical confusion

**PUT** = replace the entire resource. Send all fields; what you don't send becomes default / null.

```http
PUT /products/42
{ "name": "Phone", "price": 50000 }
```

**PATCH** = update specific fields. Only sent fields change.

```http
PATCH /products/42
{ "price": 45000 }     # name unchanged
```

The kata's `ProductPatch` uses nullable fields (`string? Name`, `decimal? Price`) so the consumer can omit fields. Inside `Patch`, `dto.Price ?? existing.Price` keeps the old value if not supplied.

In real APIs, JSON Patch (RFC 6902) is the standard for sophisticated patches:

```json
[
  { "op": "replace", "path": "/price", "value": 45000 },
  { "op": "remove",  "path": "/discontinued" }
]
```

Most teams skip JSON Patch and just use PATCH with a partial DTO — simpler, still RFC-compliant.

### Validation — return 400 (or 422) with details

A POST or PUT body that fails validation should return a 400 (or 422) with a structured error:

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "name": ["The name field is required."],
    "price": ["price must be positive"]
  }
}
```

In ASP.NET Core, `Results.ValidationProblem(errors)` produces this shape. With `[ApiController]` on a controller, model-state validation auto-returns 400 — see `web-api/008-global-exception-handler` for centralised mapping.

**Don't** leak internal exception messages or stack traces in error responses. Keep them safe and structured.

### When to return 200 vs 204 vs 201

- **200 OK** — successful, with a response body.
- **201 Created** — POST created a resource. Include the resource in the body and a `Location` header.
- **202 Accepted** — request accepted but processed async. Often returned with a status URL.
- **204 No Content** — successful, no body. Common for DELETE and PUT-with-no-return.

Pick whichever has the right semantics; HTTP clients and caches understand all of them.

### `[ApiController]` magic

When your controller has `[ApiController]`:

- Invalid model state automatically returns 400 with a problem-details body.
- Parameter binding sources are inferred (`[FromBody]` for complex types, `[FromRoute]` for route values).
- Action results are wrapped consistently.

Minimal APIs (like this kata) don't have `[ApiController]` semantics, but the same patterns apply manually via `Results.ValidationProblem`.

### What `[ApiController]` doesn't do

- It doesn't authenticate. Add `[Authorize]` separately.
- It doesn't validate business rules. DataAnnotations cover format/required; cross-field rules need explicit code.
- It doesn't handle exceptions. Pair with global exception handler middleware.

### REST design pitfalls

- **Verbs in URLs** — `/products/create` instead of `POST /products`. Wrong; the verb is in the HTTP method.
- **Inconsistent IDs** — `GET /products/42` then `POST /products/delete?id=42`. Inconsistent; use `DELETE /products/42`.
- **Returning 200 for errors** — `200 OK { "error": "not found" }`. Wrong; use 404.
- **Returning 201 without Location** — clients can't navigate to the new resource cleanly.
- **Returning 200 vs 204 inconsistently** — pick a convention per project; document it.

## Tradeoffs

- **REST conventions speed onboarding** — anyone joining the team knows what `POST /products` does.
- **Pure REST is rare in practice** — most APIs are "RESTful enough" with some action-style endpoints (`POST /orders/{id}/cancel`).
- **HATEOAS** is theoretically pure but rarely worth the complexity for typical SaaS APIs.
- **Status codes are a contract.** Changing from 404 to 200-with-error is a breaking change for clients.
- **PATCH adoption is uneven** — many teams use only POST/GET and skip PUT/PATCH. The pattern works but loses semantics.

## Alternatives

1. **gRPC** — explicit operations, no verb mapping. See `architecture/006-grpc-vs-rest-vs-graphql`.
2. **GraphQL** — single endpoint, schema-driven queries.
3. **Action-style REST** — `POST /products/{id}/discontinue` for non-CRUD operations. Pragmatic for workflow-heavy APIs.
4. **JSON Patch (RFC 6902)** — sophisticated PATCH bodies for fine-grained edits. Worth it for editor-style APIs.

## Follow-up Questions

- A client retries a POST on network failure. What might go wrong, and how do you defend? (Idempotency-Key header — see web-api/009.)
- Why is GET cached aggressively while POST isn't? (Safety + idempotency declared by the verb itself.)
- A user is authenticated but lacks permission. 401 or 403? (403 — Forbidden.)
- A duplicate POST creates the same resource twice. What's the canonical fix? (Idempotency-Key.)
- Why do some APIs use POST for read-only operations? (Hidden in URL constraints; sensitive data; complex bodies that don't fit query strings.)

## Common Mistakes

- Verb confusion — `POST /products/delete?id=42` instead of `DELETE /products/42`.
- 200 OK with `{ "error": ... }` body instead of a real 4xx code.
- POST without Location header.
- PUT that doesn't actually replace — leaves old fields untouched (that's PATCH).
- Inconsistent status codes for the same error condition across endpoints.
- Returning the full new resource on PUT but not on POST (or vice versa) — pick one convention.
- Validation errors as plain strings instead of structured per-field errors.
