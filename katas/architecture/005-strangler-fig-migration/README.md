---
id: architecture/005-strangler-fig-migration
title: "Strangler Fig — migrate legacy to modern without a Big Bang rewrite"
topic: architecture
subtopic: migration
difficulty: senior
companies: []
tags: [strangler-fig, migration, legacy, architecture]
estimated_minutes: 25
---

## Problem

Architect-level interview question:

> "What is the Strangler Fig pattern, and how is it executed in cloud migrations?"

You have a 200k-line legacy monolith. Rewriting it as a clean microservice fleet would take 18 months and risk months of downtime. Build a **Strangler Fig router** that:

- Routes traffic to legacy by default.
- Lets you gradually migrate path prefixes to a new backend.
- Supports a **mirror mode** that hits both backends, returns legacy's result, and logs differences for verification.
- Lets specific paths "fall back" to legacy even when their parent prefix has migrated.

## Clarifying Questions

- Are the new and legacy systems in the same data store, or separate?
- Can both systems write, or is one read-only? (Affects mirror semantics.)
- What's the rollback story if the new system has a bug? (Must be instant — flag flip.)
- How long is the migration expected to take — months or years? (Affects investment in tooling.)

## Solution

```csharp
public class StranglerRouter
{
    public enum Route { Legacy, New, Mirror }
    private readonly List<(string Prefix, Route Target)> _routes = new();

    public void Migrate(string prefix, Route target) =>
        _routes.Insert(0, (prefix, target));     // most-recent first; first-match-wins

    public async Task<string> HandleAsync(string path, CancellationToken ct)
    {
        var route = _routes.FirstOrDefault(r => path.StartsWith(r.Prefix)).Target;
        return route switch
        {
            Route.New => await _new.HandleAsync(path, ct),
            Route.Mirror => await MirrorAsync(path, ct),
            _ => await _legacy.HandleAsync(path, ct)
        };
    }

    private async Task<string> MirrorAsync(string path, CancellationToken ct)
    {
        var legacyTask = _legacy.HandleAsync(path, ct);
        var newTask = _new.HandleAsync(path, ct);

        var legacyResult = await legacyTask;
        var newResult = await newTask;
        if (!Equals(legacyResult, newResult)) MismatchLog.Add(...);

        return legacyResult;          // user-facing: legacy still authoritative
    }
}
```

## Walkthrough

### The metaphor

The Strangler Fig is a tropical plant that grows around a host tree, gradually consuming it until only the new fig remains. Martin Fowler borrowed the name in 2004 for a software pattern: **build the new system around the old one, redirecting traffic feature by feature, until the old one is dead and can be removed.**

The alternative — "Big Bang rewrite" — has a famous failure mode: 18 months of work, the rewrite never quite reaches feature parity, the team falls behind on the legacy maintenance, and eventually the rewrite is cancelled. Joel Spolsky's [classic essay](https://www.joelonsoftware.com/2000/04/06/things-you-should-never-do-part-i/) has the prototypical example (Netscape → Mozilla).

The Strangler Fig spreads the risk: you ship the new system **continuously**, in slices, while the legacy keeps running.

### The router is the whole thing

The pattern's core mechanism is a **routing facade** that sits in front of both backends. Consumer code talks only to the facade; the facade decides which backend handles each request.

```text
                     ┌────────────────┐
  Consumer  ──→     │ Strangler Router │
                     └────────────────┘
                        │      │
                  ┌─────┘      └──────┐
                  ↓                   ↓
            ┌──────────┐         ┌──────────┐
            │  Legacy  │         │   New    │
            └──────────┘         └──────────┘
```

The router's logic is just a config table:

```text
/api/v2/orders/    →  New
/api/v2/users/     →  Mirror
/api/v1/legacy/    →  Legacy
[everything else]  →  Legacy   (default)
```

You change the table — you don't change consumer code, deploy schema changes, or rewrite middleware.

### Migration phases

#### 1. **Pure pass-through (zero risk)**

The router sits in front, routes everything to legacy. Verifies no perf regression, no broken contracts. Runs for a week.

#### 2. **First slice — read-only, low-stakes**

Pick a small endpoint with no writes (e.g., `/api/users/{id}` GET). Implement it in the new backend. Migrate that one route.

```csharp
router.Migrate("/api/users/profile", Route.New);
```

If broken, instant rollback is one line:

```csharp
router.Migrate("/api/users/profile", Route.Legacy);
```

#### 3. **Mirror mode — verify before flipping**

Before migrating a write or important read, run **mirror mode** for days/weeks:

- Both backends serve the request.
- Legacy's result is returned to the user.
- The new backend's result is compared and logged.

Until the mismatch log is empty (or known-and-acceptable differences explained), don't flip. The kata's `Mirror_mode_calls_both_returns_legacy_result_and_logs_mismatches` test demonstrates this.

#### 4. **Cutover**

```csharp
router.Migrate("/api/users/", Route.New);    // mirror → new
```

Legacy stops handling these requests. If something breaks, flip back to mirror or legacy.

#### 5. **Carve-outs — falling back specific paths**

Sometimes a parent prefix migrates but a sub-path needs to stay on legacy temporarily. The kata's "first-match-wins" rule with prepended migrations supports this:

```csharp
router.Migrate("/api/v2/", Route.New);              // bulk migration
router.Migrate("/api/v2/admin/", Route.Legacy);     // exception — admin still on legacy
```

Order matters: more-specific prefixes registered later (and inserted at the front of the list) override the broader earlier ones.

#### 6. **Retire legacy**

Once all routes have moved, the legacy backend is unreferenced. Audit traffic for a final week, then decommission.

### Why mirror mode is the secret weapon

For risky migrations (financial data, user-facing UI, search rankings), mirror mode answers the question: **"Does the new system produce the same results?"**

```text
Legacy result:  { user: "alex", balance: 1500.00 }
New result:     { user: "alex", balance: 1500.00 }
                                                  ✓ match

Legacy result:  { user: "alex", orders: 17 }
New result:     { user: "alex", orders: 18 }      ✗ mismatch — investigate
```

You only need to flip after the mismatch rate is acceptable. For some systems, "acceptable" is 0.0 %. For others, you'd accept 0.01 % differences (different sort tiebreakers, different decimal rounding) once you've classified them.

GitHub did this for their Ruby → Go migration; Stack Overflow did it for their .NET Framework → .NET Core migration. The pattern is mature and well-tested.

### Where it lives

The router can live in many places, each with tradeoffs:

| Layer            | Pro                                      | Con                                |
|------------------|------------------------------------------|-------------------------------------|
| **Reverse proxy** (nginx, Envoy, YARP) | Zero app-layer change; instant flips via config reload | Limited logic; harder to do mirror+compare |
| **API Gateway** (Kong, Tyk, Azure API Management) | Built-in observability, auth integration | Vendor lock-in |
| **Application code** (the kata's pattern) | Maximum flexibility, easy mirror mode | Coupled to the router runtime |
| **Service mesh** (Istio, Linkerd) | Cross-cutting; no per-app code | Heavy ops investment |

For a small team, an in-process router is the fastest start. For mature platform teams, Envoy/YARP at the edge is more standard.

### The cloud-migration angle

When the question is "how do you migrate to the cloud?", the Strangler Fig is the answer for most cases:

```text
Phase 1: Lift-and-shift legacy to the cloud (VM-based) — zero-change.
Phase 2: Stand up modern cloud services (containers, managed DBs).
Phase 3: Strangler-route traffic to modern services, slice by slice.
Phase 4: Decommission VM-hosted legacy.
```

This is far less risky than "rewrite and deploy directly to the cloud". You're already in production while the migration runs.

### What the pattern doesn't solve

- **Data migration** is a separate concern. If the new system's DB schema differs, you need either:
  - Dual-writes (both systems write; one is canonical).
  - CDC-based sync (legacy writes; new system mirrors via change events).
  - Eventual cutover (point in time when the new system becomes canonical).
- **Backwards-incompatible API contracts** still need versioning. The router can route v1 to legacy and v2 to new, but v1 client → v2 backend doesn't work without translation.
- **Stateful sessions** (cookies, server-side state) need careful handling. Sticky routing or shared session store.
- **Schema migrations** need their own discipline (see [data/006-ef-migrations-bulk](../../data/006-ef-migrations-bulk) for the zero-downtime rules).

### When NOT to use it

- **The legacy is small and well-tested.** A 5,000-line app rewrite + cutover may be simpler than the dual-running operational cost.
- **The new system has a fundamentally different domain model.** If migration requires data reshape that legacy can't run alongside, dual-running is impossible — you need a full cutover.
- **Regulatory / compliance freezes** — some industries forbid running old and new logic on the same dataset.

In these cases, smaller-than-Big-Bang patterns (feature flags, dark deploys) may be the better fit.

## Tradeoffs

- **Risk reduction is the main payoff.** Each slice is independently shippable and revertible.
- **Operational cost is the main toll.** Two systems running in parallel means double the deployments, monitoring, debugging.
- **Mirror mode is mandatory for high-stakes migrations.** Skip it only when the new system is already battle-tested in another context.
- **Migration is slow.** A typical Strangler Fig takes 6–24 months. Plan accordingly.
- **The router itself is simple** — don't over-engineer it.

## Alternatives

1. **Big Bang rewrite** — fast in calendar time when it works, catastrophic when it doesn't. Rarely the right choice.
2. **Branch by abstraction** (Fowler) — finer-grained than Strangler Fig; refactor in place rather than dual-running.
3. **Parallel run** — run legacy and new on the same input, compare outputs; cut over on confidence. Effectively Strangler Fig's mirror mode applied broadly.
4. **Feature flags** — gradually enable new code paths within one codebase. Right when the migration is internal, not a backend swap.

## Follow-up Questions

- What does "first match wins" buy you in the routing table? Why not "longest prefix wins"?
- The new backend is faster than legacy. Mirror mode now makes every request slower. How do you handle?
- Mirror-mode mismatches are 0.5 %. Is that acceptable? (Depends — what does the diff look like? Are they all sort-order, or content?)
- Two consumer teams hit the legacy directly bypassing the router. What's your migration plan? (Coordinate; they have to adopt the router first.)
- After 12 months, the migration is at 60 %. Is that good or bad? (Depends on slice value — is the remaining 40 % the easy or the hard part?)

## Common Mistakes

- **Skipping mirror mode** for risky migrations — production bug surfaces only after cutover.
- **No rollback path** — moving migration logic into the new code instead of keeping the route table flippable.
- **Leaving the legacy running too long** — operational cost compounds; each month of dual-running is real money.
- **Trying to do a Strangler Fig and refactoring the new system at the same time** — too many moving parts.
- **Believing the migration will take 6 months** when it'll take 18.
- **Stopping at 80 %** — the last 20 % is always the hardest. Plan to finish.
