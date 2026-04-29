---
id: web-api/006-jwt-auth-policies
title: "Wire up JWT bearer auth and three policies — and prove a wrong-key token is a 401, not a 403"
topic: web-api
subtopic: auth
difficulty: mid
companies: [Microsoft, Razorpay, Amazon, Swiggy]
tags: [jwt, authentication, authorization, policies, claims, asp-net-core]
estimated_minutes: 25
---

## Problem

You have an ASP.NET Core minimal API with four endpoints:

| Route | Auth requirement |
| --- | --- |
| `GET /public` | anonymous |
| `GET /me` | any authenticated user |
| `GET /admin` | role `admin` |
| `POST /payments/approve` | scope `payments.approve` **and** `email_verified=true` |

Wire up JWT bearer authentication and the policies. Then explain — without running the code — what status code each of these returns:

1. `GET /me` with no `Authorization` header
2. `GET /admin` with a valid token whose `role` is `user`
3. `GET /admin` with a token *signed by a different key*
4. `POST /payments/approve` with `scope=payments.approve` but missing `email_verified`

The interviewer is looking for the 401-vs-403 distinction and the failure mode of each `TokenValidationParameters` check.

## Clarifying Questions

- HS256 (symmetric) or RS256 (asymmetric)? For a single-process service, HS256 is fine; for service-to-service, RS256 with JWKS rotation is the production answer.
- What's the clock skew tolerance? `JwtBearerOptions.TokenValidationParameters.ClockSkew` defaults to **5 minutes** — most "expired token still works" interview tricks hinge on this.
- Should `role` claims map to `ClaimTypes.Role`? If you keep `MapInboundClaims = true` (the default), they will. We turn that off and set `RoleClaimType = "role"` so the JWT stays clean.
- Where does the signing key live? Config? Key Vault? Rotated how often? (Out of scope for this kata, but the right follow-up.)

## Solution

Two files: [`Solution/JwtAuthApp.cs`](Solution/JwtAuthApp.cs) wires up auth + the three policies and exposes a token issuer for tests. The endpoints use minimal API:

```csharp
app.MapGet("/public",   () => Results.Ok("ok")).AllowAnonymous();
app.MapGet("/me",       (ClaimsPrincipal u) => Results.Ok(u.Identity?.Name)).RequireAuthorization();
app.MapGet("/admin",    () => Results.Ok("admin-area")).RequireAuthorization(AdminPolicy);
app.MapPost("/payments/approve", () => Results.Ok("approved")).RequireAuthorization(PaymentsApproverPolicy);
```

The validation parameters that matter:

```csharp
o.TokenValidationParameters = new TokenValidationParameters
{
    ValidateIssuer = true,           ValidIssuer   = options.Issuer,
    ValidateAudience = true,         ValidAudience = options.Audience,
    ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(options.SigningKey),
    ValidateLifetime = true,         ClockSkew     = options.ClockSkew,
    NameClaimType = "sub",           RoleClaimType = "role",
};
```

The policies:

```csharp
o.AddPolicy("RequireAdmin",        p => p.RequireRole("admin"));
o.AddPolicy("PaymentsApprover",    p => p
    .RequireClaim("scope", "payments.approve")
    .RequireClaim("email_verified", "true"));
```

Tests in [`Tests/JwtAuthAppTests.cs`](Tests/JwtAuthAppTests.cs) spin up a real `WebApplication` with `TestServer`, mint tokens with known claims/keys, and assert each path independently.

## Walkthrough

ASP.NET Core's auth pipeline runs in two stages:

```
Request ──► UseAuthentication() ──► UseAuthorization() ──► Endpoint
              │                          │
              │ produces                  │ consumes ClaimsPrincipal +
              │ HttpContext.User          │ checks the endpoint's policy
              ▼                          ▼
         401 if scheme rejects       403 if user is authenticated
         the credentials             but lacks the required claims
```

That distinction — **401 = "I don't know who you are"**, **403 = "I know who you are and you can't"** — is exactly why a wrong-key token returns 401 (the JwtBearer handler refuses to set `User`) but a valid token without `role=admin` returns 403 (`User` is set, the policy fails).

What `JwtBearerHandler.HandleAuthenticateAsync` actually does, in order:

1. Pulls the bearer token off the `Authorization: Bearer <token>` header.
2. Hands it to `JwtSecurityTokenHandler.ValidateToken` with `TokenValidationParameters`.
3. That call:
   - parses header + payload + signature
   - looks up `IssuerSigningKey` and verifies the HMAC — wrong key throws `SecurityTokenSignatureKeyNotFoundException`
   - checks `iss` against `ValidIssuer` — mismatch throws `SecurityTokenInvalidIssuerException`
   - checks `aud` against `ValidAudience` — mismatch throws `SecurityTokenInvalidAudienceException`
   - checks `exp` against `DateTime.UtcNow + ClockSkew` — past throws `SecurityTokenExpiredException`
4. Any of those throws → `AuthenticationResult.Fail` → `User` not set → authorisation middleware sees `User.Identity.IsAuthenticated == false` → **401**.

Then `UseAuthorization()` runs the policy:

1. The endpoint's `RequireAuthorization("RequireAdmin")` attaches an `AuthorizeAttribute` with `Policy = "RequireAdmin"`.
2. `AuthorizationMiddleware` resolves `IAuthorizationService` and calls `AuthorizeAsync(user, policy)`.
3. Each `IAuthorizationRequirement` runs against `user.Claims`. `RequireRole("admin")` checks for a claim whose `Type == RoleClaimType` (which we set to `"role"`) and whose `Value == "admin"`.
4. Any requirement fails → **403**.

## Tradeoffs

- **HS256 + symmetric key** is the right call for a single-app demo and for service-internal tokens; both signer and verifier hold the same secret. For public APIs or service-to-service across trust boundaries, switch to **RS256** (asymmetric) so you can rotate the signing key without redistributing it to every verifier — fetch the public key from a JWKS endpoint instead.
- **`MapInboundClaims = false`** keeps JWT claim names (`sub`, `role`, `scope`) instead of remapping them to `http://schemas.microsoft.com/ws/2008/06/identity/claims/role` URI-style names. Cleaner logs, cleaner debugging. The cost: any code that reads `User.FindFirst(ClaimTypes.Role)` won't find it — use `RoleClaimType = "role"` so `RequireRole` still works.
- **`ClockSkew = TimeSpan.Zero`** is right for tests so expiry assertions are deterministic; in production keep the **5-minute default** — clock drift between issuer and verifier is real, especially across regions.
- **Policies vs `[Authorize(Roles = "...")]`** — policies are extensible (composite requirements, async handlers, multiple sources), centrally configured, and unit-testable. Inline role attributes scatter the same string across the codebase. Always policies.

## Alternatives

1. **Cookie auth** — for first-party browser apps, simpler than JWT. No bearer header, browser handles renewal, and you can use anti-forgery. Wrong choice for non-browser API consumers and for stateless tokens.
2. **API keys** — flat, no expiration, no scopes. Fine for machine-to-machine inside one trust boundary; doesn't carry user identity. Hard to rotate, easy to leak in logs.
3. **OIDC / OAuth2 with an external IdP** (Auth0, Azure AD, Cognito) — same JwtBearer middleware on the API; the IdP issues tokens and publishes a JWKS. Right answer for production; we just inlined the issuer here so the kata stays in one process.
4. **Custom `AuthenticationHandler<TOptions>`** — for proprietary token formats (HMAC-signed query strings, etc.). Last resort; almost always you can shape your token as a JWT instead.

## Follow-up Questions

- Where would you put the signing key, and how would you rotate it without downtime?
- A token expires mid-request stream. What's a clean UX for the client?
- How do you revoke a JWT before its expiry? (Trick question — you can't, without state. Discuss reference tokens / introspection / short-lived access + refresh.)
- The `scope` claim in OAuth2 is space-delimited (`"payments.approve payments.read"`), not multiple claims. How would `RequireClaim` need to change?
- A reverse proxy strips the `Authorization` header. How do you debug that?

## Common Mistakes

- **Forgetting `app.UseAuthentication()` before `app.UseAuthorization()`.** Authorisation runs but `User` is never populated, so every protected endpoint returns 401 — even though the token is valid. Symptom: `[Authorize]` always fails.
- **Trusting the default `ClockSkew = 5 minutes` and writing tests that assert "expired token rejected".** They pass at first, then start failing six months later when CI runs faster than dev. Pin `ClockSkew = TimeSpan.Zero` in tests.
- **Setting `ValidateAudience = false` in dev "to make it work".** Code ships to prod; suddenly any token from any of your other services authorises here. Always set the audience.
- **Confusing 401 with 403.** A wrong key, expired token, wrong issuer, wrong audience → all 401. A valid token with wrong claims → 403. Mixing these up makes log analysis painful.
- **Calling `RequireRole` when the JWT uses a non-standard role claim name** (e.g. `roles` plural, or a tenant-scoped name). Either set `RoleClaimType` in `TokenValidationParameters`, or use `RequireClaim("roles", "admin")` instead.
- **Putting the token in the URL** — gets logged in nginx, in browser history, and in third-party CDNs. Bearer tokens belong in the `Authorization` header.
