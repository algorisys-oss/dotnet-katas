---
id: architecture/007-zero-trust-architecture
title: "Zero Trust — never trust the network, verify every call"
topic: architecture
subtopic: security
difficulty: senior
companies: []
tags: [zero-trust, security, authentication, authorization, audit]
estimated_minutes: 25
---

## Problem

Architect-level question:

> "Explain the Zero Trust architecture model. How does it change the way we build internal APIs?"

The traditional model: a firewall around the perimeter; everything inside is trusted. Zero Trust says: **trust no one, verify every call.** Build a `ZeroTrustGateway` that:

1. **Authenticates** every request (validates a token, no exceptions for "internal calls").
2. **Authorises** based on policy (role + resource).
3. **Audits** every decision — allow or deny — for compliance and forensics.

## Clarifying Questions

- What's the identity provider — corporate IdP (Entra/Okta), in-house, JWT only?
- Are we protecting just app-to-app calls, or also user-to-app?
- Is the network "trusted" in any sense (private VPC, dedicated link)? In strict ZT, no.
- What's the scope — one service or platform-wide?

## Solution

```csharp
public class ZeroTrustGateway
{
    public T Execute<T>(string token, string resource, IReadOnlySet<string> requiredRoles, Func<Principal, T> work)
    {
        Principal principal;
        try { principal = _validator.Validate(token); }
        catch (TokenInvalidException ex)
        {
            _audit.Record(new AuditEntry(DateTimeOffset.UtcNow, "<unauthenticated>", resource, false, ex.Message));
            throw;
        }

        if (!requiredRoles.Overlaps(principal.Roles))
        {
            _audit.Record(new AuditEntry(..., principal.UserId, ..., false, "missing roles"));
            throw new UnauthorizedAccessException(...);
        }

        _audit.Record(new AuditEntry(..., principal.UserId, ..., true));
        return work(principal);
    }
}
```

## Walkthrough

### The traditional perimeter model

```text
Internet
   ↓
[ Firewall / WAF ]
   ↓
─────────────────── trusted boundary ───────────────────
[ App A ] ←→ [ App B ] ←→ [ DB ]
```

Once a request crosses the firewall, internal calls are treated as trusted. Service A calls service B directly — no auth check. The DB accepts any connection from inside the VPC.

This worked when:

- All services ran on a few servers in your data centre.
- The firewall was the only entry point.
- "Inside the network" was a meaningful security boundary.

It breaks when:

- One compromised internal service (or developer laptop) can reach everything.
- Cloud architectures span availability zones, regions, services.
- Lateral movement is the dominant attack pattern (after initial breach, attackers move sideways).

The 2020 SolarWinds breach was textbook: attackers got in via an update mechanism, then moved laterally because internal traffic wasn't checked.

### What Zero Trust actually requires

Three principles:

1. **Verify explicitly**: every request is authenticated, regardless of source. No "internal calls trusted by default".
2. **Use least privilege**: grant the minimum access for the task; revoke when done. No long-lived "admin" tokens.
3. **Assume breach**: design as if an attacker is already inside. Encrypt everything, log everything, segment everything.

The kata's gateway encodes principle 1: every call goes through `Execute`, every call validates the token. There's no path where internal callers skip the check.

### Token validation — the right checks

Real JWT validation (the kata uses a stub) checks **all** of:

- **Signature** — was the token signed by a trusted issuer?
- **Issuer** (`iss`) — does the issuer match what we expect?
- **Audience** (`aud`) — is this token meant for *this* service?
- **Expiry** (`exp`) — is the token still valid?
- **Not-before** (`nbf`) — is the token already active?
- **Token revocation** — has it been blacklisted? (For long-lived tokens.)

Skip any one and you have a hole. The kata's `Wrong_issuer_is_rejected` and `Expired_token_is_denied` tests cover two of these.

ASP.NET Core's `AddAuthentication().AddJwtBearer()` does all of this for you when configured correctly:

```csharp
services.AddAuthentication("Bearer")
    .AddJwtBearer("Bearer", o =>
    {
        o.Authority = "https://login.example.com";   // discovers signing keys
        o.Audience = "https://api.example.com";
        o.TokenValidationParameters = new()
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true
        };
    });
```

### Service-to-service auth — workload identity

For inter-service calls, services must have identities too. Patterns:

- **mTLS** — every service has a certificate; both sides verify each other on every connection. Common in service meshes (Linkerd, Istio).
- **Workload identity** (Azure Managed Identity, AWS IAM roles for service accounts) — short-lived tokens issued to the service automatically.
- **Client credential JWT** — service A authenticates to a token endpoint, gets a token, presents it to service B.

What you should **not** do:
- API keys in environment variables that never rotate.
- Shared secrets stored in plaintext config.
- IP allowlists as the only check.

### Authorisation — every action gated

Authentication answers "who are you?". Authorisation answers "are you allowed to do *this*?". They're different.

```csharp
// Authentication: token validates → principal "alex" with role "viewer".
// Authorisation: GET /orders/42 requires role "viewer" on resource "orders" — allowed.
//                DELETE /orders/42 requires role "admin" — denied.
```

The check happens **per request**, not once at login. An admin who's been demoted should lose access immediately, not when their token expires.

For ASP.NET Core: `[Authorize(Roles = "admin")]` or policy-based:

```csharp
services.AddAuthorization(o =>
{
    o.AddPolicy("CanDeleteOrders", p => p
        .RequireAuthenticatedUser()
        .RequireRole("admin")
        .RequireClaim("region", "in"));
});
```

For finer-grained authorisation (per-record, attribute-based), use `IAuthorizationHandler` with `AuthorizationHandlerContext` to inspect resource state.

### Audit — log every decision

Compliance, forensics, debugging — all need a trail of "who did what, when, was it allowed":

```csharp
_audit.Record(new AuditEntry(DateTimeOffset.UtcNow, principal.UserId, resource, true));
```

The kata's `Every_call_is_audited_regardless_of_outcome` test demonstrates: 3 mixed allow/deny calls → 3 audit entries.

What the entry must include:

- **Timestamp** (UTC, ms precision).
- **Principal** (user id, service id, or "<unauthenticated>").
- **Resource** + action (URL, method, target id).
- **Decision** (allow / deny).
- **Reason** (denied because expired? wrong roles? wrong audience?).
- **Trace id** for correlation across services.

For high-traffic systems, audit has its own scaling concerns (don't write to your main DB; use a separate log pipeline → Splunk / Elastic / dedicated audit store).

### Network segmentation in a Zero Trust world

ZT doesn't mean "no network protection". It layers:

1. **Network**: still segment (VPCs, security groups, namespace policies). Defence in depth.
2. **Transport**: TLS everywhere, including internal calls. mTLS for service identity.
3. **Application**: token validation per request.
4. **Data**: encryption at rest, row-level access control.

The change from perimeter security: layer 3 (application) **never assumes** layer 1 (network) is sufficient. If the firewall fails, layer 3 catches it.

### Implementation patterns in .NET

**For the API edge:**

```csharp
app.UseAuthentication();   // validates tokens
app.UseAuthorization();    // applies policies
app.MapControllers();
```

Add a middleware for audit:

```csharp
app.Use(async (context, next) =>
{
    await next();
    _audit.Record(new AuditEntry(
        DateTimeOffset.UtcNow,
        context.User?.FindFirst("sub")?.Value ?? "<unauthenticated>",
        $"{context.Request.Method} {context.Request.Path}",
        context.Response.StatusCode < 400));
});
```

**For service-to-service in .NET:**

- `Microsoft.Identity.Web` for Azure AD / Entra integration.
- `Yarp` reverse proxy with auth-aware routing for service mesh patterns.
- `Microsoft.AspNetCore.Authentication.JwtBearer` for any OIDC issuer.

### Operational reality

Zero Trust is a journey, not a product. Real adoption looks like:

1. **Add token validation** to internal APIs that don't have it.
2. **Move secrets** from env vars to a secret manager (Azure Key Vault, HashiCorp Vault).
3. **Roll out mTLS** between services (often via a service mesh).
4. **Audit everything** to a centralised log.
5. **Per-request authorisation** instead of session-level "trusted user".

Each step is months of work. Most enterprise teams adopt it incrementally over 1-3 years.

## Tradeoffs

- **Performance**: every call validates a token. Cache the public keys (JWKS); the validation is microseconds, not the bottleneck.
- **Operational complexity**: more identities, more secrets, more rotation. Worth it for the security properties.
- **Developer experience**: harder to "just call the internal service" while debugging. Tooling helps (CLI tools that mint dev tokens).
- **Audit volume**: full-fidelity audit can dwarf your application logs. Plan storage and retention.
- **Compliance dividend**: ZT architecture answers many audit checklist items by construction.

## Alternatives

1. **Perimeter security** — fewer moving parts, but one breach owns everything.
2. **Service mesh** (Istio, Linkerd) — implements ZT primitives at the network layer; less app-side work.
3. **Cloud IAM** (AWS IAM, Azure RBAC) — service-to-service auth via cloud identities. Works for managed services; harder for custom apps.
4. **Mutual TLS only** — strong identity but no per-action authorisation.

## Follow-up Questions

- A backend service is compromised. In a perimeter model, what's the blast radius? In ZT, what changes?
- Why isn't a private VPC enough?
- The audit log itself is a target. How do you protect it?
- A token is valid for 8 hours. Is that ZT-compatible? (Closer to short-lived = more ZT; refresh tokens help.)
- A service-to-service call uses a static API key. How do you migrate to ZT?

## Common Mistakes

- **Internal calls bypass auth** "because they're inside the firewall" — the perimeter model in disguise.
- **Long-lived static tokens** — defeat the "verify per request" intent.
- **Audit log not separated** — same DB, same risk.
- **No revocation mechanism** — a compromised token is valid until expiry.
- **Authorization at login only** — role changes don't take effect.
- **mTLS without authorization** — proves identity, doesn't constrain action.
