---
id: web-api/005-api-versioning-strategies
title: "You're about to break a field in your public API. Pick a versioning strategy and defend it"
topic: web-api
subtopic: versioning
difficulty: senior
companies: [Swiggy, Zomato, Razorpay]
tags: [versioning, breaking-changes, uri, header, media-type]
estimated_minutes: 30
---

## Problem

Your API returns `{ amount: 100, currency: "INR" }`. The product team wants `amount` to become a structured object `{ minor: 10000, currency: "INR" }` (smallest unit, easier on clients, aligns with Stripe). You have 40 integration partners; half will never migrate.

1. List the common API versioning strategies. Which would you pick here and why?
2. Show the URL shape(s) and the controller/minimal-api registration for your pick.
3. What does the server side of "support both versions concurrently" actually cost? (Code paths, storage, telemetry.)
4. When is it correct to break the API instead of versioning?

## Clarifying Questions

- Is the API consumed by browsers (Ajax), server-to-server (SDK), or both?
- Is there an SDK you control? (Often the SDK absorbs breaking changes; raw HTTP consumers suffer.)
- How long is the sunset window? Regulators often mandate minimums.
- Does OpenAPI tooling on the client side matter? (Header / media-type versioning breaks older OpenAPI generators.)

## Solution

**Pick URL-segment versioning** (`/v1/payments`, `/v2/payments`) for a public API with long tail of partners. It is the most explicit, easiest to route at edge (CDN rules, WAF), and OpenAPI generators handle it without custom config.

```csharp
var group = app.MapGroup("/v{version:apiVersion}/payments")
    .HasApiVersion(1.0)
    .HasApiVersion(2.0);

group.MapGet("/{id}", (int id, ApiVersion version, PaymentService svc) =>
    version.MajorVersion switch
    {
        1 => (IResult)TypedResults.Ok(svc.GetAsV1(id)),
        2 => TypedResults.Ok(svc.GetAsV2(id)),
        _ => TypedResults.BadRequest()
    });
```

Register versioning support:

```csharp
builder.Services.AddApiVersioning(opt =>
{
    opt.DefaultApiVersion = new ApiVersion(1, 0);
    opt.AssumeDefaultVersionWhenUnspecified = true;
    opt.ReportApiVersions = true;               // emits api-supported-versions header
    opt.ApiVersionReader = new UrlSegmentApiVersionReader();
}).AddApiExplorer(opt =>
{
    opt.GroupNameFormat = "'v'VVV";
});
```

## Walkthrough

Versioning is about *contracts*. A version is a snapshot of request/response shapes and error semantics that a partner can depend on. The strategy only changes **where the version marker sits in the request**.

**1. URL segment** — `/v1/users`, `/v2/users`.
- **Pros:** cache-friendly (URLs differ), trivial to route, discoverable in logs, easy to support in OpenAPI.
- **Cons:** routes multiply; the URL path "leaks" versioning into identifier-space. Strict REST purists dislike it.
- **When to use:** public APIs with many unknown clients — default.

**2. Query string** — `/users?api-version=2.0`.
- **Pros:** no URL shape changes, backward compat is automatic (missing param → default).
- **Cons:** easy to forget, can be stripped by proxies, blows cache keys if not normalized, ugly for GET + POST symmetry.

**3. Header** — `Api-Version: 2.0` or `X-Api-Version: 2`.
- **Pros:** URLs stay clean, semantic header is orthogonal to routing.
- **Cons:** invisible in browser bar and cURL commands (`-H "Api-Version: 2"` is easy to forget), caching needs `Vary: Api-Version`, OpenAPI tooling is weaker.

**4. Media type** — `Accept: application/vnd.acme.v2+json`.
- **Pros:** maximally RESTful; content negotiation is the native HTTP mechanism.
- **Cons:** clients rarely set custom Accept; ops teams can't grep logs by version easily; most SDK generators ignore the vendor prefix.

```text
Partner integration ask: "Which URL do I call?"

URL:         clear, one line. "GET https://api.acme.com/v2/users/7"
Query:       "GET https://api.acme.com/users/7?api-version=2.0"
Header:      "GET https://api.acme.com/users/7     + header Api-Version: 2.0"
Media type:  "GET https://api.acme.com/users/7     + header Accept: application/vnd.acme.v2+json"

Guess which one the partner gets wrong most often in curl.
```

**The real cost of supporting two versions concurrently.**

- **Handlers** — you write one per version (or you write one that switches). The switch is fine for trivial response shape changes; it becomes unmaintainable once v1 and v2 have divergent storage or business rules.
- **DTOs** — `PaymentV1Dto`, `PaymentV2Dto`. Don't share types; make each version a frozen record, map in one place (`PaymentMapper.ToV1`, `.ToV2`).
- **Storage** — if v2 introduces a field that v1 didn't persist, back-fill. Don't keep the storage column-less on v1 and hope.
- **Telemetry** — tag every log/metric/trace with the version. Keeps rollout graphs sane.
- **Deprecation** — `HTTP 299 Deprecation` header + `Sunset` (RFC 8594) with an ISO date. Most partners ignore it. Email the top consumers.

## Tradeoffs

- **Two "live" versions maximum.** More is chaos. Announce v3, flip a version to deprecated, delete it 6-12 months later. If you end up with 5 live versions, the problem is product discipline, not strategy.
- **Don't version internally.** Services that talk to each other should migrate in lockstep — versioning there means you're avoiding a hard conversation.
- **Feature flags vs versions.** Flags are for rollout and A/B; versions are for contract. Don't use one where the other belongs.
- **Non-breaking additions aren't versions.** Adding a field shouldn't require a new major. Clients must be written to ignore unknown fields (JSON's default). Many teams over-version because their own clients can't tolerate extra fields.

## Alternatives

1. **Only ship v1 and never break.** Rename-on-add — new fields replace old, old stay forever. Works for small surfaces; becomes a museum over years.
2. **GraphQL.** Versioning by field selection — deprecate a field, clients not requesting it are unaffected. Legitimate answer when the API is GraphQL-native; not a reason to switch.
3. **Two-pass clients.** Ship a client SDK that hides the version detail. Partners integrate against the SDK, not HTTP — you can update SDK and HTTP in lockstep. Costs you an SDK maintenance team.
4. **Breaking change with a migration window.** Announce T-90d, deprecate, break. Acceptable when the user base is reachable and small.

## Follow-up Questions

- How do you version *error responses* without breaking clients that branch on shape?
- What's the OpenAPI implication of URL-segment vs header versioning for code-generated clients?
- Explain why `Vary: Accept` on a media-type versioned endpoint is critical for CDN correctness.
- Design a strategy to run v1 and v2 off the same storage without dual-writing.
- A partner reports a "v1 behaviour change" — how do you detect whether you broke v1 (and when)?

## Common Mistakes

- Mixing URL and header strategies within the same API ("v1 is /v1/...; v2 moved to header"). Partners hate it; you hate it eventually.
- Treating every additive change as a new version. The protocol is more fragile, not less.
- Versioning the *query* `api-version` but not `Accept` — proxy strips the query on cache, you serve the wrong format.
- Keeping v1 handlers in the same controller as v2 with big `if (version == ...)` blocks that grow into a state machine.
- Announcing a sunset with no telemetry to measure who's still on v1. You won't turn it off until you can see consumers are gone.
