---
id: architecture/002-cqrs-pattern
title: "CQRS — split read and write models, and explain when it's worth the cost"
topic: architecture
subtopic: cqrs
difficulty: senior
companies: []
tags: [cqrs, architecture, event-sourcing, eventual-consistency]
estimated_minutes: 30
---

## Problem

Architect-level interview question:

> "Describe the Command Query Responsibility Segregation (CQRS) pattern. How does it complement Event Sourcing?"

Build a tiny CQRS skeleton:

- `PlaceOrderCommand` + handler — write side, runs domain logic, persists.
- `GetOrderSummaryQuery` + handler — read side, hits a different store, returns a denormalised view.

Then explain **when CQRS is worth the cost** (and when it's over-engineering).

## Clarifying Questions

- Is the read load **dramatically higher** than the write load (10×, 100×)? Read-heavy is the typical justification.
- Are the read and write models **shaped differently**? CRUD where they're identical doesn't benefit.
- Is **eventual consistency** acceptable? CQRS naturally introduces it (read side trails the write side).
- Do you also want **event sourcing**? They're independent but composable.

## Solution

```csharp
// Command — intent to change state. Returns void or just an id.
public sealed record PlaceOrderCommand(int CustomerId, IReadOnlyList<...> Items);

// Query — asks for data. Read-only.
public sealed record GetOrderSummaryQuery(int OrderId);
public sealed record OrderSummaryView(int OrderId, string CustomerName, decimal Total, int ItemCount);

public class PlaceOrderHandler : ICommandHandler<PlaceOrderCommand, int>
{
    private readonly IOrderWriteStore _store;       // writes go here
    public Task<int> HandleAsync(PlaceOrderCommand cmd, CancellationToken ct) { /* domain logic + persist */ }
}

public class OrderSummaryHandler : IQueryHandler<GetOrderSummaryQuery, OrderSummaryView>
{
    private readonly IOrderReadStore _readStore;    // reads come from here — different store
    public Task<OrderSummaryView?> HandleAsync(GetOrderSummaryQuery q, CancellationToken ct) =>
        _readStore.LoadSummaryAsync(q.OrderId, ct);
}
```

## Walkthrough

### What CQRS actually means

**Command Query Responsibility Segregation** is the rule:

- A method that **changes** state (a command) returns nothing actionable — at most an id or success/failure.
- A method that **returns** data (a query) does **not** change state.

Once you accept that rule, two consequences follow that look like extra patterns but are really just consequences:

1. **The model can be different on each side.** Writes go through rich domain objects with invariants; reads come from a denormalised, query-shaped store.
2. **The storage can be different.** The write side is SQL; the read side is Elastic / Redis / a materialised view.

The acronym is doing more lifting than the idea.

### Why split the models?

A single model trying to serve both reads and writes inherits the worst of both:

- **The write model is heavy.** Order has aggregates, items, status machines, validation. Loading it for a "show me order summary" page reads way more than needed.
- **The read model is rigid.** "I want orders grouped by customer with running totals" requires complex joins on the normalised write schema. Slow.
- **Indexes fight each other.** Indexes that speed up reads slow down writes; indexes that speed up writes are useless for reporting.

CQRS lets each side optimise independently:

```text
Write side (transactional):
  Postgres / SQL Server, normalised schema, foreign keys, ACID transactions.
  Domain entities with invariants. SaveChangesAsync.

Read side (denormalised):
  Elastic / Redis / a separate postgres view.
  One pre-joined row per "thing the UI needs", flat shape.
  Updated by a projection process (sync or async).
```

### The projection — keeping read in sync with write

After a write, the read side is stale. Options:

1. **Synchronous update**: the write handler also updates the read store. Simplest. Doubles write latency. Couples the two sides.

2. **Asynchronous via event bus**: the write handler emits an `OrderPlaced` event; a projection worker subscribes and updates the read store. Common shape.

3. **Pull from log**: outbox pattern — write side appends to an outbox table; a worker reads and projects. Resilient.

```text
[ Command ] ──┐
              ├──→ [ Write Store ]   ← strongly consistent, transactional
              │
              └──→ [ Event Bus ] ──→ [ Projection ] ──→ [ Read Store ]
                                                         ↑
                                                  eventually consistent
                                                  (ms to seconds delay)
```

The kata's `Read_and_write_stores_are_independent` test demonstrates this — placing an order fills the write store but the read store stays empty until a projection runs.

### Eventual consistency — the elephant in the room

CQRS introduces a window where the write succeeded but the read store hasn't caught up. UX implications:

- User submits an order, gets a confirmation.
- User immediately navigates to "My Orders".
- The read store doesn't have the new order yet → list shows nothing.
- 200 ms later, projection completes, refresh shows it.

Mitigations:

- **Show optimistic state on the client.** The user just acted; render the new state from the command response without re-fetching.
- **Pass a version token.** The write returns `version=42`; the read API blocks until the read store catches up to ≥ 42.
- **Fall back to write-side reads.** For "show me what I just wrote", read from the write side directly (skip the projection).
- **Just inform the user.** "Your order is being processed; it will appear shortly."

The right choice depends on UX expectations. Banking apps need stronger guarantees; social feeds tolerate seconds of staleness.

### CQRS + Event Sourcing — they compose

Event Sourcing stores the **stream of events** that produced state, instead of storing the current state directly:

```text
Without ES (state):                    With ES (events):
─────────────────                      ─────────────────
Order { Id: 1, Status: "Shipped" }     OrderPlaced(items=[...])
                                       PaymentReceived(amount=100)
                                       OrderShipped(carrier=DHL)
```

The current state is *derived* by replaying events. Combined with CQRS:

- **Write side**: append events to the event store. Domain logic runs against current state, emits new events.
- **Read side**: subscribers project events into denormalised views. Different views can be built from the same event log.

You get full audit history, can rebuild views by replay, and add new views without backfill (replay from event 0).

Costs: complexity is significant. Schema migrations are harder (events are immutable; you can't "alter" them). Event design is upfront work. Most teams adopt CQRS without event sourcing first.

### When NOT to use CQRS

- **CRUD-shaped domain.** If `Order` is just `(Id, CustomerId, Total)` with no business rules, splitting models doubles the code without payoff.
- **Read and write loads are similar.** No optimisation pressure to split.
- **The team is small** and operational complexity (extra services, projections, eventual consistency monitoring) costs more than it saves.
- **You can't tolerate eventual consistency.** Some financial / regulated domains require strict linearisability — CQRS makes that harder.

The pragmatic path: start with one model. When *specific queries* become slow or *specific commands* become tangled with read concerns, peel them off. The result looks like CQRS without the upfront cost.

### What "right-sized" CQRS looks like

For a typical SaaS / e-commerce app:

- **Commands** are explicit message classes (`PlaceOrderCommand`, `CancelOrderCommand`) handled by per-command handlers (often via MediatR).
- **Queries** are explicit too (`GetOrderSummaryQuery`), handled separately.
- **Both sides hit the same DB** initially; one Postgres instance, separate tables for normalised entities and denormalised projections.
- **Projections run in-process** as event handlers, synchronous on commit.

That's "shape" CQRS without operational complexity. Splitting stores and bringing in event sourcing comes later, when load justifies it.

### MediatR and the dispatcher

In .NET, the canonical CQRS plumbing uses **MediatR**:

```csharp
// Registration
services.AddMediatR(typeof(Program).Assembly);

// Sending
var orderId = await _mediator.Send(new PlaceOrderCommand(...));
var summary = await _mediator.Send(new GetOrderSummaryQuery(orderId));
```

MediatR routes the message to its handler via DI. Pros: clean separation, pipeline behaviours (logging, validation, transactions). Cons: indirection cost, harder to navigate in IDE.

The kata uses raw interfaces to keep dependencies small. In production, MediatR is the typical choice.

## Tradeoffs

- **CQRS pays off when reads and writes have meaningfully different shapes or scales.**
- **Eventual consistency is the operational cost.** UX must accommodate it.
- **Event sourcing is independent** — adopt CQRS first, ES only if audit history / replayability is genuinely valuable.
- **Don't pre-split for "hypothetical scale".** Premature CQRS is worse than no CQRS.
- **Per-aggregate, not whole-app.** Apply to subdomains where it earns its keep.

## Alternatives

1. **Shared model with view DTOs.** Single domain model; controllers project to flat DTOs for response. Cheap; covers most "different shape" cases.
2. **Materialised views in the database.** Native SQL feature; no app-side projection. Refresh policy is database-managed.
3. **Read replicas.** Same model, different physical DB instance. Scales reads without changing code.
4. **GraphQL** — clients shape their own queries. Not strictly CQRS but solves the "rigid read model" problem differently.
5. **Pure event sourcing** (without CQRS) — stores events, replays them on read. Possible but rare.

## Follow-up Questions

- A user places an order, then immediately requests their order list. The list is empty. Whose problem is that — UX, the projection, or the API?
- For 10k orders/sec write load, is CQRS necessary? What about 10/sec? 100/sec?
- Why is event sourcing harder to refactor than CRUD? (Events are immutable; old events have to keep replaying correctly under new code.)
- Two services share the same read store. Is that a problem? (Coupling — schema changes affect both. Generally avoid.)
- How does CQRS interact with multi-tenant SaaS? (See [architecture/003-multi-tenant-saas](../003-multi-tenant-saas).)

## Common Mistakes

- **CQRS-by-default** for CRUD apps — doubled code, no benefit.
- **Same store, same model, just different method names** — that's not CQRS, just naming.
- **Synchronous updates that defeat the point** — if the write handler also updates the read store, you've added complexity without scaling benefit.
- **Ignoring eventual consistency in UX** — users see "your order is missing" and panic.
- **Event sourcing without CQRS** — you can do it, but most ES-only systems eventually grow CQRS for read performance.
- **Single MediatR pipeline for everything** — cross-cutting transactions on queries that don't need them; reconsider per-handler.
