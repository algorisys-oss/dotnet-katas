---
id: web-api/021-feature-flags-and-config
title: "Feature flags + IConfiguration: toggle behaviour without deploying"
topic: web-api
subtopic: configuration
difficulty: mid
companies: []
tags: [feature-flags, configuration, iconfiguration, ifeaturemanager]
estimated_minutes: 15
---

## Problem

Mid interview question:

> "How would you manage app settings, secrets, and gradual feature rollout for a .NET service on Azure?"

Build:

1. An endpoint that branches on a feature flag (`NewCheckout`).
2. Config-driven defaults (Pricing:Currency, Pricing:MinOrder).
3. Tests that prove flipping the flag changes behaviour without code changes.

Then explain where secrets fit in (Azure Key Vault), and how to roll a flag to 10 % of users.

## Solution

```csharp
builder.Services.AddFeatureManagement();    // reads from "FeatureManagement" config section

app.MapGet("/checkout/{amount:decimal}", async (decimal amount, IFeatureManager features) =>
{
    if (await features.IsEnabledAsync(FeatureFlags.NewCheckout))
        return Results.Ok(new { flow = "new", ... });
    return Results.Ok(new { flow = "old", ... });
});
```

```json
// appsettings.json
{
  "FeatureManagement": {
    "NewCheckout": false
  },
  "Pricing": {
    "Currency": "INR",
    "MinOrder": 100
  }
}
```

## Walkthrough

### Why feature flags

Without flags, a new feature ships only when it's released. That couples release to deploy: every change is risky because rollback means re-deploying.

With flags:

- Deploy the new code disabled. Verify the deploy works in production.
- Flip the flag for internal users. Test in real conditions.
- Roll out to 10 % of customers. Watch metrics.
- Roll out to 100 % when confident.
- Keep the old code for some time as the rollback path; remove it after stability.

The flag becomes the release mechanism, separate from deployment. **Deploys are routine; releases are gradual.**

### `Microsoft.FeatureManagement`: the standard package

```csharp
services.AddFeatureManagement();      // reads "FeatureManagement" section
```

Then inject `IFeatureManager`:

```csharp
public class CheckoutController(IFeatureManager features)
{
    public async Task<IActionResult> Checkout()
    {
        if (await features.IsEnabledAsync("NewCheckout"))
            return RunNew();
        return RunOld();
    }
}
```

Config is hot-reloadable from `IConfiguration`. Flip a flag in `appsettings.json` (or Azure App Config) and the next call sees the new value: no restart.

### Filters: beyond simple on/off

The package supports filter-based flags:

- **PercentageFilter**: 25 % of users see it. Internal RNG; not consistent per user.
- **TimeWindowFilter**: enabled between dates.
- **TargetingFilter**: enabled for specific users / groups.

```json
{
  "FeatureManagement": {
    "NewCheckout": {
      "EnabledFor": [
        { "Name": "Microsoft.Percentage", "Parameters": { "Value": 25 } }
      ]
    }
  }
}
```

For consistent per-user rollout (same user always sees the same flag value), use `TargetingFilter` with the user's id as the targeting key.

### IConfiguration layering

ASP.NET Core's config layers (last-wins):

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. Environment variables
4. Command-line args
5. Azure App Configuration (if registered)
6. User secrets (dev only)

For production, the typical setup:

- `appsettings.json`: defaults.
- Environment variables: connection strings, instance-specific.
- Azure App Configuration: feature flags, runtime config.
- Azure Key Vault: secrets only.

```csharp
builder.Configuration
    .AddJsonFile("appsettings.json")
    .AddEnvironmentVariables()
    .AddAzureAppConfiguration(options =>
    {
        options.Connect(builder.Configuration["AppConfig:Endpoint"])
               .UseFeatureFlags();
    });
```

### Reading typed config

Three patterns:

```csharp
// 1. Direct via IConfiguration.
var currency = config["Pricing:Currency"];

// 2. Strongly typed via IOptions<T>.
public class PricingOptions
{
    public string Currency { get; set; } = "INR";
    public decimal MinOrder { get; set; } = 100m;
}
services.Configure<PricingOptions>(config.GetSection("Pricing"));
// Inject IOptions<PricingOptions>.

// 3. IOptionsMonitor<T> for hot-reload.
// Inject IOptionsMonitor<PricingOptions>; .CurrentValue reflects the latest config.
```

Use `IOptions<T>` for boot-time config, `IOptionsMonitor<T>` when you want to react to runtime changes.

### Secrets: never in appsettings.json

Secrets (DB passwords, API keys, JWT signing keys) belong in:

- **Azure Key Vault** for cloud apps.
- **User Secrets** for local dev.
- **Environment variables** for some CI / container scenarios.

The `IConfiguration` system layers all of these: secrets read by the same `config["KeyName"]` call.

```csharp
builder.Configuration.AddAzureKeyVault(new Uri("https://vault.example/"), new DefaultAzureCredential());
```

After this, `config["DatabasePassword"]` resolves from Key Vault. The app code doesn't know or care where the value came from.

**Never** commit secrets in `appsettings.json`: even encrypted. The pattern is "config layered with secrets at the top".

### Rolling a flag: production playbook

1. **Deploy the new code disabled.** Old code path is still default.
2. **Smoke-test in production with internal users.** Set targeting to your team.
3. **10 % rollout.** Set PercentageFilter to 10. Watch error rates, latency, business metrics.
4. **50 % rollout.** Same metrics; expect linear growth in usage.
5. **100 %.** Flag effectively becomes "always on".
6. **Remove the flag** after a few weeks of stability. The old code path goes too.

Step 6 is the discipline most teams skip: flags accumulate, technical debt compounds. Audit and remove old flags every quarter.

### Per-environment overrides

For test scenarios, the kata's `WebApplicationFactory.WithWebHostBuilder` lets tests inject in-memory config:

```csharp
factory.WithWebHostBuilder(b => b.ConfigureHostConfiguration(c =>
{
    c.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["FeatureManagement:NewCheckout"] = "true"
    });
}))
```

The kata's tests use this to flip flags without modifying any real config files.

### Centralised configuration: Azure App Configuration

For multi-instance services, putting flags in `appsettings.json` means each instance is configured at deploy time. A central store (Azure App Configuration) lets you:

- Flip a flag once → all instances see the change within seconds.
- Audit flag changes (who flipped what when).
- A/B test by serving different config to different deploys.

The package `Microsoft.Azure.AppConfiguration.AspNetCore` integrates this with `IConfiguration`.

### Feature flags vs config: the difference

- **Feature flags**: short-lived, binary, intended for rollout. Lives in `FeatureManagement` section.
- **Config**: long-lived, structured, defines how the app runs. Lives elsewhere (`Pricing`, `Auth`, etc.).

Don't mix. Don't put DB connection strings under `FeatureManagement`. Don't put one-time rollout flags in `Pricing`.

## Tradeoffs

The single real win is decoupling deploy from release, and the rest follows from it. Shipping code disabled means the deploy gets verified in production before anyone is exposed, the rollout is a config change rather than a build, and rollback is flipping a boolean rather than redeploying an older artifact. What you pay is that both code paths are live at once, so both have to work and both need tests.

The debt lands on the last step. Every flag is an untaken branch someone will have to reason about later, and flags accumulate faster than anyone removes them because removal is never urgent. A flag is temporary by design, so budget its removal as part of the rollout rather than as a chore, and audit whatever is left every quarter.

`PercentageFilter` and `TargetingFilter` are not interchangeable, and the difference bites in production. `PercentageFilter` rolls the dice per evaluation, so one user can get the new checkout on this request and the old one on the next, which is a support ticket rather than an experiment. `TargetingFilter` keyed on user id returns the same answer for the same user every time. Percentage is for stateless paths where flapping is harmless.

Where flags live decides how fast you can react. `appsettings.json` is free and pins each instance at deploy time, so flipping a flag means redeploying the fleet. Azure App Configuration propagates in seconds and records who changed what, which is exactly what you want mid-incident. It is also a dependency in your startup path and an availability question of its own, so the trade is reaction time against one more thing that can be down.

Secrets share the plumbing and are a different concern; conflating them is the mistake. Key Vault layers into `IConfiguration` so `config["DatabasePassword"]` resolves without the app knowing where the value came from, which is the whole point. Keep short-lived rollout flags under `FeatureManagement` and long-lived operational settings like `Pricing` somewhere else. A connection string belongs in neither.

## Alternatives

1. **LaunchDarkly / Statsig / Unleash.** Managed feature-flag SaaS with rich targeting.
2. **OpenFeature.** Vendor-neutral abstraction.
3. **Custom DB-backed flags.** For small projects; lacks observability.
4. **Compile-time flags** (`#if`): for true compile-out features; not for runtime toggles.

## Follow-up Questions

- A flag is at 10 %. A new instance starts. Does it serve to 10 % from the first request? (Yes, the percentage applies per call, not per instance.)
- A flag is targeted by user id. Tests need to "be a specific user". How? (`TargetingContext` set in middleware.)
- Why is putting secrets in `appsettings.Production.json` worse than in environment variables? (Easier to commit by accident; harder to audit access.)
- After a flag is rolled to 100 %, should you delete the old code immediately? (No, keep for 1-2 deploy cycles as rollback. Then delete.)
- Two flags interact (A on AND B off → strange behaviour). How do you detect? (Test the combinations; flag matrix audit.)

## Common Mistakes

- **Hardcoded flag literals scattered across code.** Extract to a `FeatureFlags` constants class.
- **Permanent flags.** Flag count grows, no one knows what's stale.
- **Secrets in `appsettings.json`**: committed, leaked, compromised.
- **Per-instance config.** Flag flip requires a deploy.
- **No targeting key** for percentage rollouts: same user sees flipping behaviour on every request.
- **Skipping the cleanup step.** Old code path lingers; testing burden grows.
