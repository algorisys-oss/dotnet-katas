---
id: architecture/012-domain-vs-integration-events
title: "Domain events vs integration events: what fires where"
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

### The two event types: what changes between them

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
  Schema versioning matters: old subscribers must keep working.
  Subscribers: other services you don't control.
```

A domain event is "I, the aggregate, just did this: anyone in this service who cares can react". An integration event is "the world outside this service should know that something it cares about happened."

### Why they're different shapes

Domain events tend to be **fine-grained**: one per business action:

```csharp
OrderPlaced(OrderId, Total)
PaymentReceived(OrderId, Amount, Method)
OrderShipped(OrderId, Carrier, TrackingNumber)
```

Integration events are **coarser** and **denormalised**; they include enough info that consumers don't have to call back to query state:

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

### The bridge: domain → integration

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

### Transactional outbox: the safe handoff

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

✅ **The aggregate id.** Required.
✅ **The minimum data needed by in-process handlers.** Total, status, etc.
✅ **Timestamp.** When the event was raised.

❌ **Sensitive data** unless audit-required.
❌ **Computed fields that subscribers can derive.** Keep events lean.
❌ **References to other aggregates' internals.** Only their ids.

### What to put in integration events

✅ **A globally unique event id.** For dedup at consumers.
✅ **All data the consumer needs.** Denormalise generously.
✅ **A schema version field.** Explicit versioning.
✅ **A timestamp + correlation id.** For tracing across services.

❌ **PII unless necessary and authorised.** Encrypt or omit.
❌ **References that require callbacks.** Defeats the point of decoupling.

### When ARE direct events from aggregates OK?

Inside a single bounded context with one team owning everything: the line is blurry. You can have "domain events that are also integration events" in a small, tightly-coupled system.

The line becomes important when:

- **Multiple teams** consume the events.
- **Schema evolution** is a concern (events stored / replayed).
- **Subscribers run in different processes** (microservices, serverless).

For a strict bounded context with one consumer team, the bridge is sometimes overkill. Be deliberate: don't add it cargo-cult.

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

The bridge buys one thing: freedom to rename `Total` to `Amount` without breaking four other teams. Publishing a domain event straight to the bus turns your internal aggregate model into a public contract, and every refactor afterwards becomes a cross-team migration. The price is a translation class per event and two types where the naive design has one.

That price is only worth paying when someone is on the other side. One team, one bounded context, one consumer, and the bridge is ceremony; publishing the domain event directly is the right call in a small system despite being the textbook anti-pattern. The line moves the moment a second team subscribes, or events start being persisted and replayed, because from then on the schema is something you negotiate rather than change.

The two shapes differ for a reason that outlives the coupling argument. Domain events stay lean because in-process handlers can query whatever else they need. Integration events denormalise generously, carrying `CustomerEmail` and an item summary, because otherwise every consumer calls back into your service and the decoupled bus becomes a synchronous dependency with extra steps. A consumer that has to query you was never decoupled.

The bridge needs the outbox or it is a liability. Publishing to the bus after committing the order leaves a window where the order exists and nobody was told, and retrying inside the handler does not close it, because the process can die mid-retry. Writing the integration event to an outbox table inside the order's own transaction makes the two atomic, and a relay publishes from there with retries. Without that, the bridge has only added a translation step to an unreliable handoff.

Explicit versioning in the name, `Sales.OrderPlaced.v1`, costs nothing at design time and is the only thing that makes a breaking change survivable later. Additive fields need no bump, since old consumers ignore what they do not read. Anything else needs both versions live while subscribers migrate, which is possible only if the version was part of the contract from the beginning.

## Alternatives

1. **MediatR `INotification`**: common in .NET for in-process domain events.
2. **MassTransit.** Full integration-event framework with outbox.
3. **NServiceBus.** Same space; richer features.
4. **Wolverine.** Message + outbox in one.
5. **Direct publish without bridge.** Fine for single-team, single-context systems.

## Follow-up Questions

- An aggregate emits 3 domain events in one transaction. Two integration events should fire. How do you avoid sending duplicates if the bus call retries?
- The integration event schema needs a new field. Is it backwards-compatible?
- Domain handlers run synchronously after the aggregate operation. What if one fails: what happens to the others?
- A consumer is offline for 30 minutes. The bus retains events. After it comes back, it processes 30 mins of backlog. What's the consumer's correctness guarantee?
- How does this differ from event sourcing?

## Common Mistakes

- **Publishing domain events directly to the bus.** Couples internal to external.
- **No outbox.** Events lost on partial failure.
- **Same event class for both.** Can't evolve internal model independently.
- **Tiny integration events that force callbacks.** Defeats decoupling.
- **No version field on integration events.** Consumers break on schema change.
- **PII in integration events.** Leaks across service boundaries.
