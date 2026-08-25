---
id: patterns-dsa-perf/025-saga-pattern
title: "Saga pattern: choreography vs orchestration for distributed transactions"
topic: patterns-dsa-perf
subtopic: distributed
difficulty: senior
companies: []
tags: [saga, distributed, compensation, orchestration, choreography]
estimated_minutes: 30
---

## Problem

Senior/Lead interview question:

> "How do you handle distributed transactions? Explain the Saga Pattern (Choreography vs Orchestration)."

Build a `PlaceOrderSaga` that coordinates three services (Order, Payment, Inventory) and **compensates correctly** when any step fails. Show what gets undone and in what order.

## Clarifying Questions

- Are services in-process or distributed (separate deployments / message bus)?
- Can compensations always run successfully? (Real refunds may also fail: needs retries.)
- Is there a coordinator process, or does each service trigger the next? (Orchestration vs choreography.)
- Is this a synchronous user-facing flow, or a background process?

## Solution

```csharp
public async Task<int> ExecuteAsync(int customerId, decimal amount, IReadOnlyList<string> skus, CancellationToken ct)
{
    int? orderId = null;
    string? paymentId = null;
    string? reservationId = null;

    try
    {
        orderId = await _orders.CreateOrderAsync(customerId, amount, ct);

        try { paymentId = await _payments.ChargeAsync(orderId.Value, amount, ct); }
        catch
        {
            await _orders.CancelOrderAsync(orderId.Value, ct);     // compensate
            throw;
        }

        try { reservationId = await _inventory.ReserveAsync(orderId.Value, skus, ct); }
        catch
        {
            await _payments.RefundAsync(paymentId, ct);            // reverse order:
            await _orders.CancelOrderAsync(orderId.Value, ct);     //   payment first, then order
            throw;
        }

        return orderId.Value;
    }
    catch { throw; }
}
```

## Walkthrough

### Why distributed transactions need sagas

Imagine "place an order" as one logical operation that touches three services:

```text
1. Order service:     create the order row
2. Payment service:   charge the customer
3. Inventory service: reserve stock
```

In a monolith with one DB, this is one ACID transaction: if step 3 fails, all three roll back. In a distributed system across services + databases, you can't have one transaction; each service has its own DB, and 2PC (two-phase commit) is slow, fragile, and rarely supported in practice.

The saga pattern accepts this and provides a **logical** transaction:

- **Each step is a local DB transaction** in its own service.
- **Each step has a compensating action** that semantically undoes it.
- **On failure, run the compensations in reverse order** for completed steps.

The result is **eventual consistency**: at the end, either all steps succeeded, or all completed steps have been undone. There's a window mid-saga where the system has partially committed state: that's the cost.

### Compensation order matters

The kata's `Inventory_failure_compensates_payment_AND_order_in_reverse_order` test:

```
Step 1: CreateOrder        ✓
Step 2: Charge payment     ✓
Step 3: Reserve inventory  ✗ (fails)

Compensation order (reverse):
  Refund payment   ← step 2's compensation
  Cancel order     ← step 1's compensation
```

You undo in the **opposite** order from forward execution. Why?

- Each compensation may depend on state from earlier steps. Refunding requires the payment record to exist.
- The system's invariants are restored layer by layer. Cancelling the order first might trigger cleanup that conflicts with the refund.

### Compensations are SEMANTIC, not technical

A traditional rollback restores the byte-level state. A compensation can't:

- The payment was charged: the bank already moved money. The compensation is a **refund** (a new record), not "uncharge".
- The order was sent to a fulfilment partner; you can't unsend the SOAP call. The compensation is a **cancellation message**.
- An email was sent; you can't recall it. The compensation is "send an apology email".

So compensations are domain-defined operations. They share the structure of normal business actions; the system distinguishes them by intent and audit trail, not by reverting bytes.

### Orchestration vs Choreography

Two flavours of saga.

#### Orchestration (the kata's pattern)

A central coordinator (the saga) calls each service in turn and decides what to do on failure.

```text
[ Saga Coordinator ]
       │
       ├─→ OrderService.CreateOrder
       ├─→ PaymentService.Charge
       ├─→ InventoryService.Reserve
       │
       └─→ on failure: call compensations in reverse
```

✅ **Centralised flow.** Easy to understand, debug, change.
✅ **Decisions in one place.** "What counts as failure?" lives with the saga.
✅ **Easy to add new steps.** The saga changes; services don't.

❌ **Single point of coordination.** If the saga process dies mid-flow, must persist state for restart.
❌ **Tight coupling.** The saga knows about every service it calls.

#### Choreography (event-driven)

No coordinator; services emit events that other services react to.

```text
OrderService creates order   → emits "OrderCreated"
PaymentService listens       → charges → emits "PaymentCharged"
InventoryService listens     → reserves → emits "InventoryReserved"
                             → on failure: emits "PaymentFailed" / "OutOfStock"

Compensation:
PaymentService listens for "InventoryFailed"   → refunds
OrderService listens for "PaymentRefunded"     → cancels
```

✅ **Loose coupling.** Services don't know about each other; just publish events.
✅ **Naturally distributed.** No central process to scale or harden.

❌ **Hard to follow.** Flow is implicit across many event handlers.
❌ **Hard to add a new step.** You may need to change several services to react.
❌ **Race conditions** are easier to introduce: out-of-order events.

#### Which to pick

- **Few steps, well-known flow, central business logic** → orchestration. (Most order/payment flows.)
- **Many independent services, no central authority, evolving event vocabulary** → choreography. (Microservice meshes.)
- **Hybrid**: some flows orchestrated (high-stakes, audit needs), others event-driven (loose-coupling, fanout).

### Saga state and recovery

A long-running saga must survive process restarts. Persist the saga state:

```csharp
public sealed class SagaState
{
    public Guid SagaId { get; init; }
    public string Status { get; set; }   // "InProgress", "Completed", "Compensating", "Compensated"
    public Dictionary<string, object> CompletedSteps { get; set; }
}
```

After each step, save state. On startup, resume in-flight sagas from the persisted state. Frameworks like **MassTransit Sagas**, **NServiceBus Sagas**, **Wolverine** do this automatically.

### What if a compensation fails?

The kata assumes compensations always succeed. Reality: refunds fail, cancellations time out. The saga must:

1. **Retry the compensation with backoff.**
2. **Eventually escalate to manual intervention** if retries exhaust; this is the DLQ pattern at the saga level.
3. **Log every step transition** for audit and recovery.

Some systems use **partial compensation** with manual fixup: the saga marks the step as "needs operator attention" and leaves the system in a documented partial state. Banks accept this; consumer apps usually can't.

### Idempotency requirement

Saga steps may be invoked multiple times due to retries or restarts. Each step (and each compensation) must be **idempotent**:

```csharp
// CreateOrder must dedupe by SagaId or input.
public async Task<int> CreateOrderAsync(int customerId, decimal amount, CancellationToken ct)
{
    var existing = await _db.Orders.FirstOrDefaultAsync(o => o.SagaId == _sagaId, ct);
    if (existing is not null) return existing.Id;   // dedup
    // ... create
}
```

Without idempotency, retries create duplicates and compensations may run twice (refunding twice, etc.). This is the same constraint as outbox + at-least-once delivery; it propagates throughout distributed systems.

### Comparison to event sourcing

Event sourcing stores every state change; sagas are how you orchestrate **multi-aggregate** state changes. They're complementary:

- **Event sourcing**: how each service stores its state.
- **Saga**: how multiple services coordinate a logical transaction.

You can do sagas without event sourcing (most teams do: relational DB + saga state table).

## Tradeoffs

The saga's premise is that you cannot have the property you want. Three services with three databases cannot share one ACID transaction, and 2PC buys that property at a price, locks held across network calls and a coordinator that is a single point of failure, which cloud-native systems declined to pay. You trade atomicity for eventual consistency and accept a window where the order exists but the payment has not settled.

Orchestration versus choreography is coupling against legibility, and legibility usually wins for money flows. The coordinator knows about all three services, which is coupling, and in exchange the entire flow including every failure decision reads top to bottom in one file. Choreography decouples the services and scatters the flow across event handlers, so answering "what happens when inventory fails" means reading four codebases. Pick choreography when services are genuinely independent and the event vocabulary keeps growing; pick orchestration when someone will have to explain the flow to an auditor.

Compensations being semantic rather than technical is the part candidates underestimate. A refund is a new ledger entry, not the erasure of a charge. A cancellation message is not an unsent SOAP call. An apology is not an unsent email. Every compensation is therefore a business operation someone must specify, and some steps have no compensation at all, which is a good reason to order the saga so the irreversible step runs last.

Reverse order is not a convention. Refunding needs the payment record step 2 created, and cancelling the order first can trigger cleanup that removes state the refund depends on. Undo in the opposite direction or the compensations start failing on each other.

Idempotency is the non-negotiable that makes the rest work. Retries and restarts will re-invoke steps, so `CreateOrder` must dedupe on saga id and a refund must not fire twice. Without it, recovery is more dangerous than the failure it is recovering from.

The kata's honest gap is the compensation that itself fails. Real refunds time out. The production answer is bounded retries with backoff, then a documented partial state escalated to an operator, which needs persisted saga state and a status field rather than a `try/catch` in one method. Once you are there, a workflow engine such as Temporal or Durable Functions already owns the state machine, retries, and timers, and hand-rolling becomes a choice you should make on purpose.

## Alternatives

1. **2PC (XA transactions)**: distributed ACID across DB + queue. Slow, fragile, mostly retired in cloud-native architectures.
2. **Eventual consistency without sagas.** Fire and forget; manual reconciliation. Cheap but error-prone.
3. **Try-Confirm-Cancel (TCC)**: variant of saga with explicit reservation phase. Used in payment processing.
4. **Workflow engines** (Temporal, Cadence, Camunda, Azure Durable Functions): sagas with built-in state, retries, timers. Right for complex multi-step workflows.

## Follow-up Questions

- A saga is mid-flow when the host crashes. Three steps committed; the fourth was never attempted. What does the new instance do on startup?
- Why is choreography harder to test than orchestration?
- A compensation step itself fails permanently. What's the recovery path?
- How do you handle a saga that needs human approval mid-flow? (Suspend, wait for event, resume.)
- Compare the saga pattern to a database-level distributed transaction (XA). When would you choose XA in 2025?

## Common Mistakes

- **Forgetting reverse-order compensation.** Cancelling order before refunding payment can break the refund (no order context).
- **Non-idempotent steps.** Retries create duplicates.
- **Mixing orchestration and choreography mid-flow.** Confusing; pick one.
- **Compensation that throws on missing prior step.** The second compensation can't run if the first failed silently.
- **No saga state persistence.** Process restart loses in-flight transactions.
- **Compensation is just deletion.** Usually wrong. Compensations are documented business actions (refund, cancellation), not row deletions.
- **Treating compensation failures as retry-forever.** Eventually move to manual queue.
