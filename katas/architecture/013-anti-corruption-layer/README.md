---
id: architecture/013-anti-corruption-layer
title: "Anti-Corruption Layer — keep the legacy model from infecting the new one"
topic: architecture
subtopic: legacy
difficulty: senior
companies: []
tags: [acl, legacy-integration, ddd, adapter, translation]
estimated_minutes: 18
---

## Problem

Architect-level question:

> "You need new services to coexist with a hard-to-change legacy system. How would you use an anti-corruption layer?"

Build:

1. A `LegacyCustomerRecord` with cryptic field names (`CUST_ID`, `FNAME`, `STATUS_CD`, `DT_OF_BIRTH` as a string).
2. A modern `Customer` domain model with clean names, value objects, and proper types.
3. A `CustomerAcl` that translates between them in both directions.

Then explain why ACL is mandatory when integrating with legacy that you can't change, and where it fits in DDD.

## Solution

```csharp
public class CustomerAcl
{
    public Customer Translate(LegacyCustomerRecord legacy)
    {
        return new Customer(
            Id: legacy.CUST_ID,
            FullName: $"{legacy.FNAME.Trim()} {legacy.LNAME.Trim()}",
            DateOfBirth: ParseDate(legacy.DT_OF_BIRTH),
            Status: MapStatus(legacy.STATUS_CD),
            Address: new Address(...),
            Balance: legacy.BAL_AMT);
    }

    public LegacyCustomerRecord TranslateBack(Customer customer) { ... }
}
```

## Walkthrough

### What "corruption" means here

A legacy system has its own model — schema, naming, conventions, types. If you let that model leak into your new code, your new code:

- **Inherits the cryptic names** (`CUST_ID`, `FNAME`).
- **Inherits the bad types** (date as a string, boolean as `Y`/`N`).
- **Inherits the tangled rules** (status codes meaningful only to old documentation).
- **Cannot evolve independently** — every legacy quirk becomes a bug surface.

That's the "corruption". An **Anti-Corruption Layer** is a translation boundary: legacy concepts stop here; the modern code uses clean, deliberate types.

### Where the ACL sits

```text
[ Modern service (clean domain) ]
              │
              ↓
       [   ACL  ]    ← translation only
              ↓
[ Legacy system (cryptic, brittle) ]
```

Outside the ACL, no code references `LegacyCustomerRecord`. Inside, all the translation lives in one place.

### Why bidirectional translation matters

Most ACLs need both directions:

- **Read**: legacy → modern. The new code consumes legacy data.
- **Write**: modern → legacy. The new code's changes flow back to legacy.

Both translations preserve identity (same `Id` round-trips) but normalise everything else. The kata's `Roundtrip_preserves_data` test verifies that translating both directions doesn't lose information.

### What translation actually does

Cleanups the kata's ACL performs:

| Legacy | Modern | Translation |
|---|---|---|
| `FNAME` + `LNAME` (separate) | `FullName` (single) | Combine with space; split on round-trip |
| `DT_OF_BIRTH = "15-08-1990"` | `DateOnly` | Parse / format |
| `STATUS_CD = 1` | `CustomerStatus.Active` | Lookup table both ways |
| `ADDR_LN1` + `CITY` + `ST` + `PIN` | `Address` value object | Compose |
| `BAL_AMT` (decimal) | `Balance` (decimal) | Direct |

The modern model uses **value objects** (`Address`, `CustomerStatus`) where the legacy uses bare fields. The ACL is where these domain types are constructed.

### Why a thin ACL beats wholesale refactor

A common alternative: "let's rewrite the legacy data layer". This rarely works because:

- Legacy has 20 years of accumulated quirks; rewrites take longer than expected.
- Other systems depend on the legacy schema; you can't unilaterally change it.
- Business runs on the legacy data; downtime to migrate is expensive.

The ACL is **incremental modernisation**: the new code uses clean models without waiting for legacy to die. Strangler Fig (see `architecture/005-strangler-fig-migration`) is the macro pattern; ACL is the micro tool.

### When the ACL is more than translation

Sometimes legacy semantics are wrong, not just clunky:

- Legacy `STATUS_CD = 4` means "deceased" but is mixed with "closed".
- Legacy `BAL_AMT` is in paise; modern code wants rupees as decimal.
- Legacy joins customer + address in one record; modern model splits.

The ACL absorbs these too. It's an opportunity to **fix systemic issues at the boundary** without modifying legacy.

### Multiple ACLs for multiple integrations

If you integrate with three legacy systems (mainframe, old CRM, vendor billing), each gets its own ACL. Don't unify them — the legacy systems have different shapes, different evolution rates, different teams. Translating each independently keeps the boundaries clean.

### ACL as the only place dependency on legacy lives

A good test: search the codebase for `LegacyCustomerRecord`. It should appear only:

- In the `Acl.cs` file.
- In the test for the ACL.

If it appears in services, controllers, or domain code, the corruption has leaked. Refactor to push the translation up to the boundary.

### Where ACL sits in DDD vocabulary

In Domain-Driven Design, an ACL sits at the **context boundary**. Each bounded context has its own model; when contexts need to talk and their models differ enough, an ACL translates. Common cases:

- New microservice consuming a legacy monolith's API.
- Two bounded contexts within one company that have evolved separately.
- Third-party SaaS integrations (Salesforce, SAP) where the vendor model is fixed.

### Lifetime of an ACL

ACLs are usually **permanent**. Some teams plan to remove them once legacy is retired — but legacy rarely fully retires. The ACL becomes part of the production architecture.

If legacy IS being phased out (Strangler Fig in progress), the ACL shrinks naturally as fewer routes flow through legacy. When the last legacy table is dropped, the ACL goes with it.

### Performance — translation is cheap

For a record-at-a-time translation, the ACL adds microseconds. For bulk operations (loading 100k legacy records), batch the translation:

```csharp
public IEnumerable<Customer> TranslateAll(IEnumerable<LegacyCustomerRecord> legacy) =>
    legacy.Select(Translate);
```

The translation is per-record, fast. The bottleneck is usually the legacy data access (slow query, slow API), not the translation.

### Testing an ACL

Two test layers:

1. **Per-translation unit tests**: each field's translation is correct.
2. **Round-trip tests**: legacy → modern → legacy preserves identity.

The kata's tests cover both. For ACLs against real legacy systems, also include **fixture-based tests** with real legacy data dumps to catch edge cases the synthetic tests miss.

### When NOT to use an ACL

- **Greenfield**: no legacy to corrupt the model. Don't build an ACL preemptively.
- **Trivial integration**: if the legacy shape is already clean (e.g., a well-designed third-party API), you don't need translation; just use it directly.
- **Team owns both sides**: refactor the model in place rather than build a translation layer.

## Tradeoffs

- **ACL is permanent in most legacy integrations** — accept it.
- **One ACL per legacy system** — don't unify them.
- **Bidirectional** when both reads and writes go through.
- **Catch and fix systemic issues at the boundary** — value objects, type cleanup, status normalisation.
- **No legacy types outside the ACL** — search the codebase to verify.

## Alternatives

1. **Direct integration** — accept legacy types in your code. Fast to start, painful to evolve.
2. **Database view layer** — translation in SQL views instead of code. Works for read-only; write-back is harder.
3. **API gateway translation** — central translation outside the service. Useful when many services consume the same legacy.
4. **Full rewrite** — replace legacy. Big-bang risk; rarely the right answer first.

## Follow-up Questions

- Legacy adds a new status code. Where does the change land? (ACL — extend the mapping.)
- The modern code splits `FullName` into `FirstName` + `LastName`. Does the ACL care? (Yes — translation back to `FNAME`/`LNAME` changes; tests cover.)
- Two services consume the same legacy customer data. Do they share an ACL? (No — each service's ACL is local; they may evolve differently.)
- The ACL has a bug — wrong status mapping. Where does the fix live? (One file — that's the ACL's value.)
- For 1M-record bulk imports, is per-record translation fast enough?

## Common Mistakes

- **Legacy types leak into services / controllers** — corruption complete.
- **One mega-ACL for multiple legacy systems** — translation boundaries blur.
- **Skipping reverse translation** — write paths break.
- **No round-trip tests** — translation drift goes unnoticed.
- **ACL as the place to put business logic** — keep it pure translation; logic lives in the modern domain.
- **Treating ACL as temporary** — usually it's permanent.
