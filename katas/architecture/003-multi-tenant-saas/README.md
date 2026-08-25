---
id: architecture/003-multi-tenant-saas
title: "Multi-tenant SaaS: siloed databases vs pooled (row-level), and how to pick"
topic: architecture
subtopic: multi-tenancy
difficulty: senior
companies: []
tags: [multi-tenant, saas, architecture, isolation, row-level-security]
estimated_minutes: 30
---

## Problem

Architect-level question:

> "Design a multi-tenant SaaS architecture. Compare siloed databases vs pooled databases (row-level security). How do you handle tenant customization without forking the codebase?"

Build:

- A **pooled** model: one database, every row tagged with `TenantId`, every query filters.
- A **siloed** model: connection-string-per-tenant resolver, one database per customer.

Demonstrate the safety pattern that prevents one tenant from seeing another's data, and explain the operational tradeoffs.

## Clarifying Questions

- How many tenants: tens, thousands, hundreds of thousands?
- Are tenants of similar size, or do you have a few "whales" (large enterprises) and many small ones?
- Are there compliance / regulatory requirements (GDPR data residency, SOC 2, HIPAA) that mandate isolation?
- Can tenants be onboarded automatically, or is each onboarding a sales-led project?
- Do tenants need custom schema (extra fields, custom workflows)?

## Solution

```csharp
// Pooled: every row carries TenantId; every query filters by it.
public class PooledOrderQueries
{
    private readonly TenantContext _tenant;
    private readonly IOrderRepository _repo;

    public Task<IReadOnlyList<Order>> GetAllOrdersAsync(CancellationToken ct) =>
        _repo.GetByTenantAsync(_tenant.TenantId, ct);

    public async Task<int> SaveAsync(Order order, CancellationToken ct)
    {
        order.TenantId = _tenant.TenantId;     // FORCE override; never trust caller input
        return await _repo.AddAsync(order, ct);
    }
}

// Siloed: per-tenant connection string. One DB per tenant.
public class SiloedConnectionResolver
{
    public string Resolve(string tenantId) => _tenantConnectionStrings[tenantId];
}
```

## Walkthrough

### Three models on a spectrum

```text
                 Isolation         Cost / tenant       Operational complexity
                 ───────────       ─────────────       ──────────────────────
Siloed (DB)      strongest          highest             high (per-tenant ops)
Schema-per-tenant medium             medium              medium
Pooled (RLS)     weakest             lowest              lowest
```

#### 1. Siloed: one database per tenant

```text
[ Tenant Acme ]   →   [ Acme's DB ]
[ Tenant Globex ] →   [ Globex's DB ]
[ Tenant Init ]   →   [ Init's DB ]
```

✅ **Strongest isolation.** A bug in the app cannot leak data across tenants because the connection itself doesn't reach other tenants' data.
✅ **Compliance-friendly.** Easy to demonstrate that Tenant A's data lives only on Tenant A's database (data residency, GDPR).
✅ **Per-tenant scaling.** Bigger tenants get bigger DBs; performance is bounded by their own usage.
✅ **Easy backup / restore per tenant.**

❌ **Operational cost scales with tenants.** 10,000 Tenants = 10,000 databases to provision, monitor, patch, back up.
❌ **Cross-tenant analytics is harder.** Federated queries or ETL into a separate warehouse.
❌ **Schema migrations are 10,000× the work.** Though tools like Flyway / EF migrations + parallel deploys handle it.

Who uses it: enterprise SaaS where each tenant is a paying ₹100k/month customer with regulatory requirements. Salesforce-style.

#### 2. Schema-per-tenant: one schema, shared database server

```text
[ DB Server ]
   ├── schema_acme
   │     ├── Orders
   │     └── Customers
   ├── schema_globex
   │     ├── Orders
   │     └── Customers
   └── schema_init
         ├── Orders
         └── Customers
```

A middle ground: one DB instance, schema namespacing per tenant. Postgres `SET search_path` or SQL Server schema names route queries.

✅ **Better isolation than pooled.** Schema-level GRANTs prevent cross-tenant access.
✅ **Cheaper than siloed.** One DB instance, lower fixed costs.
✅ **Per-tenant migrations possible.** Though usually you deploy them in lockstep.

❌ **Schema explosion.** 10K tenants means 10k schemas; PostgreSQL handles it but tools strain.
❌ **Connection pool partitioning.** Each tenant ideally gets its own pool, otherwise schema switching cost dominates.

Who uses it: mid-tier SaaS (think Atlassian Cloud); rare in green-field new projects.

#### 3. Pooled: shared schema, row-level isolation

```text
[ DB Server ]
   └── public.Orders
         ├── (id=1, tenant_id="acme",   customer="alex", ...)
         ├── (id=2, tenant_id="globex", customer="priya", ...)
         └── (id=3, tenant_id="acme",   customer="bob",   ...)
```

One table per entity; every row carries `tenant_id`. Every query filters by it.

✅ **Cheapest.** Onboarding a new tenant is one INSERT, not provisioning a database.
✅ **Cross-tenant operations are trivial.** Analytics, batch jobs, reporting queries see all tenants natively.
✅ **Single migration applies to all tenants instantly.**
✅ **Best for many small tenants.** 100K freemium users at ₹0/month is unaffordable in siloed mode.

❌ **Weakest isolation.** One missing `WHERE tenant_id = ?` and you've leaked. A single buggy query can compromise all tenants at once.
❌ **Compliance is harder to demonstrate.**
❌ **The "noisy neighbour".** One tenant's heavy query can slow every other tenant.

Who uses it: most B2C and SMB-focused SaaS. Slack, GitHub Free, Dropbox.

### The pooled-model safety pattern

In a pooled architecture, the **single most important** rule is: **every query must filter by tenant**. Get this wrong once and you have a data breach.

Mitigations from least to most robust:

#### Convention: every repository method requires tenant id

```csharp
public Task<List<Order>> GetByTenantAsync(string tenantId, CancellationToken ct);
```

The repository method's signature forces the caller to provide a tenant id. Catch in code review.

#### Tenant context object: the kata's pattern

```csharp
public class PooledOrderQueries
{
    private readonly TenantContext _tenant;
    private readonly IOrderRepository _repo;

    public Task<IReadOnlyList<Order>> GetAllOrdersAsync(CancellationToken ct) =>
        _repo.GetByTenantAsync(_tenant.TenantId, ct);    // injects tenant
}
```

The query class can't be constructed without a `TenantContext`. Service-locator-style "let me peek at all data" is impossible: the API doesn't exist.

#### EF Core global query filters

```csharp
modelBuilder.Entity<Order>()
    .HasQueryFilter(o => o.TenantId == _tenantContext.TenantId);
```

Every LINQ query against `Orders` automatically gets the filter appended in SQL. Forgetting is harder. Override with `.IgnoreQueryFilters()` only when explicit.

#### Database-level Row Level Security (RLS)

PostgreSQL and SQL Server support RLS:

```sql
CREATE POLICY tenant_isolation ON orders
    USING (tenant_id = current_setting('app.tenant_id'));
```

The DB itself enforces: even raw SQL through a backdoor connection respects the policy. Safest. Requires every connection to set `app.tenant_id` on session start.

This is **defence in depth**: app-level filtering + EF query filters + DB-level RLS. Three layers; one bug doesn't breach.

#### Force-override on writes

The kata's `SaveAsync` overwrites `order.TenantId` before persisting:

```csharp
order.TenantId = _tenant.TenantId;   // never trust caller-supplied value
```

Without this, a malicious caller could set `TenantId = "victim"` in their JSON payload and write into someone else's account.

### Tenant customization: the "fork the codebase?" trap

Customers ask for custom fields, custom workflows, custom branding. The wrong answer: a Git branch per tenant.

Right answers, in increasing complexity:

#### Per-tenant configuration / feature flags

```csharp
if (_tenantConfig.IsEnabled("custom-onboarding-flow"))
    return RunCustomOnboarding();
return RunDefaultOnboarding();
```

For binary "on/off" features. Use a feature management library (LaunchDarkly, OpenFeature).

#### Custom fields via a JSON column

```csharp
public class Customer
{
    public int Id { get; set; }
    public string TenantId { get; set; }
    public string Name { get; set; }
    public JsonDocument? CustomFields { get; set; }   // tenant-defined extras
}
```

Tenant defines a schema (in their UI); your code reads and validates against their schema. Postgres `jsonb` + GIN indexes handles this performantly.

#### Plugin / extension architecture

Larger SaaS exposes hooks where tenants register custom logic: webhooks, scripted workflows (Salesforce Apex), embedded JavaScript (Stripe Tax functions). Each is isolated; tenant code can't break other tenants.

The line you don't cross: **never modify core code per tenant**. The day you do, your testing matrix multiplies by tenant count and your build pipeline collapses.

### Cross-cutting concerns

Whatever the model, you need:

- **Tenant resolution per request.** JWT claim, subdomain, header. Set early in the pipeline.
- **Audit logging with tenant id.** Every write captures who and which tenant.
- **Per-tenant rate limiting.** One tenant's outage shouldn't affect others.
- **Per-tenant resource quotas.** Storage, API calls, seats. Enforced before the work starts.
- **Tenant-aware monitoring.** Dashboards split by tenant; per-tenant SLOs.

### A pragmatic real-world choice

For a B2B SaaS with 100–10,000 tenants of mixed size, the typical winning architecture:

- **Pooled DB** for the bulk of tenants. One Postgres cluster.
- **EF Core query filters + RLS** for defence in depth.
- **Per-tenant database** for top-tier customers who pay for it (premium isolation as a feature).
- **Per-tenant subdomain** (`acme.app.example.com`) for branding and easy tenant resolution.
- **Feature flags + custom fields** for per-tenant variations; never branch the code.

The point is to **start pooled** and **migrate specific tenants out** when their requirements (size, compliance, reliability) earn the operational cost.

## Tradeoffs

Isolation and cost per tenant move in opposite directions, and tenant count decides which one you optimise. Siloed puts each customer behind their own connection, so an application bug cannot leak across tenants because the connection itself cannot reach the other data. That is worth paying for across 50 enterprise accounts and impossible across 100,000 freemium ones, where onboarding would mean provisioning a database instead of running one INSERT.

The pooled model concentrates its entire cost in one failure mode. Every isolation guarantee rests on `WHERE tenant_id = ?` being present in every query, forever, in code nobody has read for two years. Miss it once and you have breached every tenant at the same time, not one. That asymmetry is why the answer is layered rather than disciplined: the tenant context object makes an unscoped query unrepresentable, EF query filters catch the LINQ you forgot, and database RLS catches the raw SQL that went around both. Three layers, because one layer has one bug.

Stamping `TenantId` on write is a separate concern from filtering on read, and the easier one to forget. A caller who puts `"tenantId": "victim"` in a JSON payload is not making a mistake, and none of the read-side filters do anything about it. The write path has to discard what arrived and set the value from the authenticated request context.

Noisy neighbours are the operational tax nobody prices in advance. Pooled tenants share a query planner, a buffer cache, and a connection pool, so one customer's unindexed report degrades everyone else. Siloed makes that tenant's problem theirs alone. Per-tenant rate limits and quotas are how pooled systems approximate the isolation they gave up, and approximation is the right word.

The hybrid is where mature SaaS lands, and it is a pricing decision as much as an architectural one. Pooled for the long tail, siloed for tenants whose size or compliance requirements justify the operational cost, with premium isolation sold as a feature rather than absorbed as overhead. Start pooled, because migrating one tenant out later is a bounded piece of work while consolidating 10,000 databases into one is not.

## Alternatives

1. **Containerised tenants** (one deployment per tenant): extreme isolation; high cost. Right when each tenant's customizations are deep enough that they're effectively different products.
2. **Schema-per-tenant.** Middle ground; rare in green-field projects.
3. **Hash-partitioned DB sharding.** One DB cluster, sharded by tenant hash. Scales pooled to billions of rows.
4. **Read replicas per tenant.** Distributed read load while keeping one write primary.
5. **Edge isolation** (Cloudflare Workers, Lambda@Edge): per-tenant routing at the network layer.

## Follow-up Questions

- A tenant requests their data be deleted (GDPR). Easy in siloed; how do you do it in pooled?
- A tenant needs hard data residency in EU only. Does pooled work? (Probably not without per-region clusters.)
- Top customer Acme is making 80 % of all queries. What's your plan? (Migrate Acme to siloed; rest stay pooled.)
- A new feature requires a schema change. How do you roll it out across pooled and siloed tenants?
- How do you load test a pooled architecture for "one noisy tenant"? (Inject load skew; verify per-tenant isolation via rate limits.)

## Common Mistakes

- Forgetting `WHERE tenant_id = ?` once: full data breach.
- Trusting caller-supplied `TenantId` in writes: same.
- Promising siloed isolation but secretly running pooled: compliance audit fails.
- Branching the codebase per tenant: operational hell within a year.
- "Soft delete" without tenant scoping: the row is still discoverable cross-tenant.
- Cross-tenant analytics that bypasses the tenant filter for performance: the bypass becomes the leak.
