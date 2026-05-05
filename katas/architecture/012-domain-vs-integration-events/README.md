---
id: architecture/012-domain-vs-integration-events
title: "Domain events vs integration events — what fires where"
topic: architecture
subtopic: events
difficulty: senior
companies: []
tags: [ddd, domain-event, integration-event, event-driven, architecture]
estimated_minutes: 22
---

## Problem

Architect-level question:

> "Explain domain events versus integration events in a .NET microservices architecture."

Build:

1. **Domain events** (`OrderPlaced`, `OrderCancelled`) emitted by an aggregate, dispatched **in-process** to subscribers in the same bounded context.
2. **Integration events** (`OrderPlacedIntegration`) published to an external bus for **other services** to consume.
3. A **bridge** that translates a domain event into an integration event when the change needs to escape the service.

Then explain why mixing them is the canonical mistake.

## Walkthrough

### The two event types — what changes between them

```text
Domain events:
  ─────────────
  Same process.
  Same bounded context.
  Same transaction (or post-commit).
  Names match the domain (OrderPlaced).
  Schema can change with code refactor.
  Subscribers: in-process handlers.

Integration events:
  ──────────────────
  Cross-service.
  Travel via queue / event bus.
  Eventually consistent.
  Names are part of a stable cross-team contract.
  Schema versioning matters — old subscribers must keep working.
  Subscribers: other services you don't control.
```

A domain event is "I, the aggregate, just did this — anyone in this service who cares can react". An integration event is "the world outside this service should know that something it cares about happened."

### Why they're different shapes

Domain events tend to be **fine-grained** — one per business action:

```csharp
OrderPlaced(OrderId, Total)
PaymentReceived(OrderId, Amount, Method)
OrderShipped(OrderId, Carrier, TrackingNumber)
```

Integration events are **coarser** and **denormalised** — they include enough info that consumers don't have to call back to query state:

```csharp
OrderPlacedIntegration(
    Id,
    OrderId,
    Total,
    CustomerEmail,            ← denormalised so downstream doesn't query our DB
    Items,                    ← summary; consumers see what they need
    OccurredAt)
```

The kata's `OrderPlacedIntegration` includes `CustomerEmail` for that reason. Downstream services (email, fulfilment, CRM) can act without a callback into the order service.

### The bridge — domain → integration

```csharp
public class OrderPlacedToIntegrationBridge : IDomainHandler<OrderPlaced>
{
    public async Task HandleAsync(OrderPlaced @event, CancellationToken ct)
    {
        var order = _orderLookup(@event.OrderId);
        await _publisher.PublishAsync(new OrderPlacedIntegration(
            Guid.NewGuid(),
            order.Id,
            order.Total,
            order.CustomerEmail,
            @event.OccurredAt), ct);
    }
}
```

The bridge is a **domain event handler** that publishes an integration event. The order service:

1. Aggregate emits `OrderPlaced` (domain event).
2. In-process subscribers run (audit log, cache invalidation).
3. The bridge subscriber translates into `OrderPlacedIntegration` and publishes to the bus.
4. Other services consume the integration event.

Domain events stay internal; the bridge controls what crosses the boundary.

### Why not just use one type for both?

A common anti-pattern: publish the domain event directly to the bus.

```csharp
// Anti-pattern
await _bus.PublishAsync(new OrderPlaced(orderId, total));
// ↑ Now external consumers depend on YOUR internal model.
```

Problems:

- **Schema coupling**: rename `Total` to `Amount` internally and downstream services break.
- **Granularity mismatch**: external consumers want `(OrderId, Total, CustomerEmail)` but your domain event has only `(OrderId, Total)`. They have to call back.
- **Versioning**: every aggregate change becomes a cross-team breaking change.

The bridge is a deliberate boundary: internal events evolve freely; external events are stable contracts.

### Transactional outbox — the safe handoff

Publishing to a bus from the same process that committed the DB change has a famous failure mode (see `patterns-dsa-perf/024-outbox-pattern`):

```text
1. Save order to DB.            ✓
2. Publish to bus.              ✗  (network glitch)
                                  Now order exists but the world doesn't know.
```

The fix: **outbox table**. The bridge writes the integration event to an outbox table in the same DB transaction as the order. A relay process reads the outbox and publishes asynchronously, with retries.

```csharp
// Bridge writes to DB outbox, not directly to the bus.
public async Task HandleAsync(OrderPlaced @event, CancellationToken ct)
{
    _db.OutboxEvents.Add(new OutboxEvent
    {
        Id = Guid.NewGuid(),
        Type = "OrderPlacedIntegration",
        Payload = JsonSerializer.Serialize(new OrderPlacedIntegration(...))
    });
    // SaveChangesAsync happens with the order's transaction.
}
```

The bridge is now safe under all failure modes: either both DB rows commit, or neither does.

### Naming convention

Domain events: past-tense in the ubiquitous language.

```text
OrderPlaced
PaymentReceived
ShipmentDispatched
```

Integration events: same past tense, but team-prefixed and version-clear:

```text
Sales.OrderPlaced.v1
Sales.OrderPlaced.v2
```

The version in the name signals "this is a contract; it has revisions". Subscribers can opt into a specific version.

### What to put in domain events

✅ **The aggregate id** — required.
✅ **The minimum data needed by in-process handlers** — total, status, etc.
✅ **Timestamp** — when the event was raised.

❌ **Sensitive data** unless audit-required.
❌ **Computed fields that subscribers can derive** — keep events lean.
❌ **References to other aggregates' internals** — only their ids.

### What to put in integration events

✅ **A globally unique event id** — for dedup at consumers.
✅ **All data the consumer needs** — denormalise generously.
✅ **A schema version field** — explicit versioning.
✅ **A timestamp + correlation id** — for tracing across services.

❌ **PII unless necessary and authorised** — encrypt or omit.
❌ **References that require callbacks** — defeats the point of decoupling.

### When ARE direct events from aggregates OK?

Inside a single bounded context with one team owning everything — the line is blurry. You can have "domain events that are also integration events" in a small, tightly-coupled system.

The line becomes important when:

- **Multiple teams** consume the events.
- **Schema evolution** is a concern (events stored / replayed).
- **Subscribers run in different processes** (microservices, serverless).

For a strict bounded context with one consumer team, the bridge is sometimes overkill. Be deliberate — don't add it cargo-cult.

### Connection to event sourcing

Event sourcing (see `architecture/004-event-sourcing`) stores domain events as the source of truth. **Domain events are persistent**; the aggregate's state is derived by replay.

Integration events are still separate even in event-sourced systems. The bridge converts persisted domain events into stable cross-service contracts when changes need to leave the service.

### Summary table

| Aspect | Domain event | Integration event |
|---|---|---|
| Scope | One bounded context | Across bounded contexts |
| Transport | In-process dispatcher | Queue / event bus |
| Consumers | Same service | Other services |
| Schema | Evolves with code | Stable contract, versioned |
| Granularity | Fine | Coarse / denormalised |
| Delivery | Synchronous (or post-commit) | Eventually consistent |
| Naming | Domain language | Public contract |

## Tradeoffs

- **Two event types is a deliberate boundary** — protects internal evolution from external coupling.
- **Skip the bridge in tightly-coupled monoliths** — overhead without benefit.
- **Use outbox for the bridge** — safe handoff under failure.
- **Denormalise integration events** — consumers shouldn't have to call back.
- **Version integration events explicitly** — additive changes ideal; breaking changes are major versions.

## Alternatives

1. **MediatR `INotification`** — common in .NET for in-process domain events.
2. **MassTransit** — full integration-event framework with outbox.
3. **NServiceBus** — same space; richer features.
4. **Wolverine** — message + outbox in one.
5. **Direct publish without bridge** — fine for single-team, single-context systems.

## Follow-up Questions

- An aggregate emits 3 domain events in one transaction. Two integration events should fire. How do you avoid sending duplicates if the bus call retries?
- The integration event schema needs a new field. Is it backwards-compatible?
- Domain handlers run synchronously after the aggregate operation. What if one fails — what happens to the others?
- A consumer is offline for 30 minutes. The bus retains events. After it comes back, it processes 30 mins of backlog. What's the consumer's correctness guarantee?
- How does this differ from event sourcing?

## Common Mistakes

- **Publishing domain events directly to the bus** — couples internal to external.
- **No outbox** — events lost on partial failure.
- **Same event class for both** — can't evolve internal model independently.
- **Tiny integration events that force callbacks** — defeats decoupling.
- **No version field on integration events** — consumers break on schema change.
- **PII in integration events** — leaks across service boundaries.
