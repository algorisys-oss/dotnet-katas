---
id: architecture/004-event-sourcing
title: "Event Sourcing — store the events, not the state"
topic: architecture
subtopic: event-sourcing
difficulty: senior
companies: []
tags: [event-sourcing, ddd, audit, replay, architecture]
estimated_minutes: 30
---

## Problem

Architect-level question:

> "What is Event Sourcing, and when is it appropriate to use?"

Build a `BankAccount` aggregate that stores its history as **events** instead of the current state. The current balance is *derived* by replaying `AccountOpened`, `MoneyDeposited`, `MoneyWithdrawn`, `AccountClosed`. Show how to reconstruct the aggregate from history and why this gives you "free" audit, replay, and time-travel.

## Clarifying Questions

- Do you need a complete audit trail (regulated, financial, compliance) or just the current state?
- Will you need to query historical state ("what was the balance on Jan 5?")?
- How do you handle schema evolution as events accumulate over years?
- Is the team comfortable with the operational complexity (snapshots, projections, replay)?

## Solution

```csharp
public abstract record DomainEvent(Guid AggregateId, DateTimeOffset OccurredAt);
public sealed record MoneyDeposited(Guid AggregateId, DateTimeOffset OccurredAt, decimal Amount) : DomainEvent(...);

public class BankAccount
{
    public decimal Balance { get; private set; }
    private readonly List<DomainEvent> _uncommitted = new();
    public IReadOnlyList<DomainEvent> UncommittedEvents => _uncommitted;

    public void Deposit(decimal amount)
    {
        if (amount <= 0) throw new ArgumentException(...);
        Apply(new MoneyDeposited(Id, DateTimeOffset.UtcNow, amount));
    }

    private void Apply(DomainEvent e)
    {
        ReplayEvent(e);                  // mutate state
        _uncommitted.Add(e);             // record for persistence
    }

    private void ReplayEvent(DomainEvent e)
    {
        switch (e)
        {
            case AccountOpened o:    Id = o.AggregateId; Owner = o.Owner; break;
            case MoneyDeposited d:   Balance += d.Amount; break;
            case MoneyWithdrawn w:   Balance -= w.Amount; break;
            case AccountClosed _:    IsClosed = true; break;
        }
    }

    public static BankAccount FromHistory(IEnumerable<DomainEvent> events)
    {
        var acc = new BankAccount();
        foreach (var e in events) acc.ReplayEvent(e);
        return acc;
    }
}
```

## Walkthrough

### State-stored vs event-stored

Most CRUD systems store **current state**:

```text
Accounts table:
  Id   | Owner | Balance | Updated_At
  ─────┼───────┼─────────┼──────────
  42   | alex  | 1500    | 2026-05-05

Each write overwrites the row. History is gone unless you added audit columns by hand.
```

Event-sourced systems store the **stream of changes**:

```text
Events table:
  AggregateId | Sequence | EventType        | Payload                    | OccurredAt
  ────────────┼──────────┼──────────────────┼────────────────────────────┼───────────
  42          | 1        | AccountOpened    | { owner: "alex" }          | 2026-04-01
  42          | 2        | MoneyDeposited   | { amount: 1000 }            | 2026-04-15
  42          | 3        | MoneyDeposited   | { amount: 500 }             | 2026-04-20
  42          | 4        | MoneyWithdrawn   | { amount: 300 }             | 2026-05-01
  42          | 5        | MoneyDeposited   | { amount: 300 }             | 2026-05-05
```

The current balance (1500) is **derived** by replaying:

```
0 → +1000 = 1000 → +500 = 1500 → -300 = 1200 → +300 = 1500
```

### What event sourcing buys you

**Free audit log.** Every state change is permanent and immutable. "Why is the balance 1500?" → show the events. Compliance requirements (banking, healthcare, finance) often mandate this; ES gives it for free.

**Time travel.** Want to know the balance on April 16th? Replay events up to that timestamp:

```csharp
var balance = events.Where(e => e.OccurredAt < new DateTime(2026, 4, 16))
                    .Aggregate(0m, (b, e) => e is MoneyDeposited d ? b + d.Amount : ...);
```

**New views without backfill.** A new feature wants "average monthly deposit". You don't need to re-derive from current state — just write a new projection that consumes the same event stream. The events were always there.

**Bug fixes via replay.** Found a bug in the deposit handler? Fix the code, replay the events, get correct state without data migrations.

**Conformance debugging.** Production state diverged from expected? Replay events through the corrected logic locally; compare. Bisect by event sequence to find the divergent moment.

### What it costs

**More complexity.** Two stores conceptually (events + projections). Two consistency models (event store is strongly consistent; projections are eventually consistent).

**Schema evolution is harder.** Events are immutable; you can never "alter" a 5-year-old event. Versioning strategies:

- **Tolerant reader**: handlers handle missing fields gracefully (default-value patterns).
- **Up-cast on read**: read old events, transform to new shape in memory, never persist the change.
- **Copy-and-transform stream**: rare, expensive — duplicate the entire event store with transformed events.

You'll think about each new event for "what happens in 5 years when this changes?".

**Read performance**: replaying 1M events to derive current state is slow. Mitigations:

- **Snapshots**: every N events, persist current state. Replay starts from latest snapshot + remaining events.
- **Projections**: maintain denormalised read models updated by event handlers. The aggregate is rebuilt from events; queries hit projections.

**Operational learning curve**: developers must think in events ("what happened?") not in CRUD ("what's true?"). Domain modelling shifts.

### When ES is the right call

✅ **Audit requirements** — banking, payroll, medical records, legal documents.
✅ **Multi-step business processes** — order flows, claims processing, trading.
✅ **Time-aware queries** — "show me the state on date X" is a normal feature.
✅ **You're already doing CQRS heavily** — ES + CQRS pair naturally.
✅ **The domain has rich, evolving events** — "OrderPlaced", "OrderShipped", "OrderRefunded" matter independently.

### When ES is wrong

❌ **CRUD-shaped domain** — "Customer profile management" doesn't need 50 events when current state is what matters.
❌ **Greenfield + small team** — the operational cost is high; new teams should ship CRUD first and migrate later if needed.
❌ **Domain experts can't think in events** — if no one in the business says "the order was placed, then paid, then shipped", you'll be inventing events.
❌ **You don't actually need the audit history** — just add `created_at`, `updated_at`, soft-delete and call it done.

### The aggregate's role in ES

In the kata, `BankAccount` is the aggregate. It has two responsibilities:

1. **Validate commands** ("can I withdraw 500 if balance is 100?"). State-based, requires Balance to be loaded.
2. **Emit events** that record what happened.

The pattern: load events from the store → replay to rebuild state → run command (validate) → emit new events → append to store.

```text
Time:     [load + replay]     [command]     [append]
                       ↓        ↓             ↓
        ┌────────────┐    ┌──────────┐  ┌──────────┐
events ─→ BankAccount → command runs → new events → events store
        └────────────┘    └──────────┘  └──────────┘
              ↑                            │
              └────────────────────────────┘
              the aggregate doesn't persist, only events do
```

### Snapshots — keeping replay fast

After 10,000 events, replaying to load an aggregate is slow. Snapshot policy:

```csharp
if (eventsSinceLastSnapshot >= 100)
{
    await _snapshotStore.SaveAsync(aggregate.Id, version, aggregate.GetState());
    eventsSinceLastSnapshot = 0;
}

// Load:
var snapshot = await _snapshotStore.LoadLatestAsync(id);
var events = await _eventStore.ReadFromAsync(id, snapshot.Version);
var aggregate = BankAccount.FromSnapshot(snapshot).ApplyEvents(events);
```

Snapshots are an optimisation, not the source of truth. The events are.

### Projections — read models built from events

For read queries, don't replay events — maintain a projection:

```csharp
public class BalanceProjection : IEventHandler<MoneyDeposited>, IEventHandler<MoneyWithdrawn>
{
    public Task Handle(MoneyDeposited e) => UpdateBalance(e.AggregateId, +e.Amount);
    public Task Handle(MoneyWithdrawn e) => UpdateBalance(e.AggregateId, -e.Amount);
}
```

Stored in a regular SQL table or Redis. Eventual consistency: projection lags events by ms-to-seconds.

This is where ES + CQRS meet. The write side is event-sourced; the read side is projection-driven.

### Real-world stack picks

**.NET ES libraries:**

- **EventStoreDB** — purpose-built event store with subscriptions, projections, ACL.
- **Marten** (Postgres-backed) — mature ES + document DB hybrid; popular in C# ES community.
- **Equinox** (F#) — functional ES; Backend-for-Frontend with multiple backing stores.
- **Wolverine** — messaging + saga + outbox; can pair with any event store.

For learning, hand-rolling on Postgres or SQL Server (events table + projections) is fine and teaches the concepts.

### Migrating to / from ES

**To ES from CRUD**: Plan for a year. Start with one bounded context. Run both stores in parallel until you trust the events.

**Off ES** (rare): keep the projection, replay from events one last time, cut the event store. The projection becomes your CRUD source of truth.

The decision is rarely reversible cheaply. Choose with eyes open.

## Tradeoffs

- **Audit and replay are free**, but you pay in operational and conceptual complexity.
- **Schema evolution is the dominant long-term cost.** Plan for it on day one.
- **Snapshots and projections are mandatory** beyond toy scale.
- **Event design is upfront work.** "PriceWasUpdated" or "ProductRepriced"? Names matter; they're permanent.
- **CQRS + ES** is the canonical pairing; one without the other is rare in production.

## Alternatives

1. **CRUD with audit columns** (`created_at`, `updated_at`, `deleted_at`, history table) — covers 80 % of audit needs without ES.
2. **Temporal tables (SQL Server)** / system-versioned tables — DB-level row history. No event modeling.
3. **CDC (Change Data Capture)** — derive an event stream from DB changes. Reverse-direction ES.
4. **Append-only log + materialised views** — same shape as ES at lower abstraction (Kafka + projections).
5. **Domain events without sourcing** — emit events for downstream effects, but the source of truth is still CRUD state.

## Follow-up Questions

- What's the difference between domain events and event sourcing? (Domain events fire from state changes; ES makes them the state.)
- A bug deposited 0 instead of 100 in 50 events. How do you fix the data?
- An event needs a new field. How do you migrate without breaking old events?
- What does "snapshot" mean in ES, and when do you take one?
- The projection lag is 30 seconds. The user just deposited and refreshes; they see the old balance. How do you handle?

## Common Mistakes

- **Reading current state from the event store directly** — replay every time is slow. Use projections.
- **Mutable events** — events must be immutable; "fixing" a wrong event creates audit nightmares. Append a corrective event instead.
- **No versioning strategy** — events from year 1 don't deserialize correctly when class shape evolves.
- **Calling them "events" but they're CRUD** — "CustomerUpdated" with all 50 fields is a CRUD update, not an event. Use intent-named events ("EmailChanged", "AddressUpdated").
- **Snapshots as the source of truth** — they're an optimisation; events are the truth.
- **No projection for queries** — every API call replays events; latency explodes with history depth.
