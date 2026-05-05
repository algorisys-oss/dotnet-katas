---
id: patterns-dsa-perf/024-outbox-pattern
title: "Outbox pattern — at-least-once delivery, retries, dead-letter queues"
topic: patterns-dsa-perf
subtopic: messaging
difficulty: senior
companies: []
tags: [outbox, messaging, retry, dlq, distributed, at-least-once]
estimated_minutes: 28
---

## Problem

Senior/Lead interview question:

> "How do you handle message delivery failures? Explain dead-letter queues (DLQ) and retry policies. What happens if a consumer processes a message but crashes before acknowledging it?"

The simple "save order, then publish to queue" sequence has a tragic failure mode:

```text
1. Save order to DB.
2. Publish "OrderPlaced" to queue.   ← what if this throws or the process dies here?
```

If step 1 succeeds and step 2 doesn't, the order exists but no one downstream knows. Build the **outbox pattern**: the message is persisted in the same DB transaction as the business write, then a background relay publishes it. Show the retry, the DLQ, and the at-least-once-with-dedup contract.

## Clarifying Questions

- Is the queue local (in-process) or external (RabbitMQ, Kafka, Service Bus)?
- Can downstream consumers be idempotent? (Required for at-least-once.)
- What's the SLA — "eventual delivery within N seconds" or "exactly when business commits"?
- Do you have access to the business DB, or only an API in front of it?

## Solution

```csharp
public class FakeDb
{
    public List<string> Orders { get; } = new();
    public List<OutboxMessage> Outbox { get; } = new();

    // Atomic — both happen in the same transaction.
    public void SaveOrderAndEnqueue(string order, OutboxMessage msg)
    {
        Orders.Add(order);
        Outbox.Add(msg);
    }
}

public class OutboxRelay
{
    public async Task<int> ProcessOnceAsync(CancellationToken ct)
    {
        var batch = _db.ReadPending(limit: 100);
        foreach (var msg in batch)
        {
            try { await _publisher.PublishAsync(msg, ct); _db.Processed.Add(msg.Id); }
            catch
            {
                if (msg.RetryCount + 1 >= _maxRetries)
                {
                    DeadLetter.Add(msg);
                    _db.Processed.Add(msg.Id);   // remove from active queue
                }
                else
                {
                    // increment retry count and try again later
                }
            }
        }
    }
}
```

## Walkthrough

### Why "save then publish" is broken

```csharp
// THE BROKEN PATTERN:
public async Task PlaceOrderAsync(Order order)
{
    await _db.OrdersAddAsync(order);                         // ← step 1
    await _bus.PublishAsync(new OrderPlaced(order.Id));      // ← step 2
}
```

Three failure modes:

1. **Step 1 succeeds, step 2 throws** (queue is down): order is in DB, downstream services never hear about it. Inventory isn't deducted, email isn't sent.

2. **Step 1 succeeds, process crashes between steps**: same outcome as above. The crash can be GC, OOM, deploy mid-call, host restart.

3. **Step 2 succeeds, step 1 fails to commit**: downstream sees an order that doesn't exist. Customer gets an email about an order they didn't place.

You cannot atomically commit "DB write + remote publish" with traditional 2PC unless your DB and queue both participate (rare and slow). The **outbox pattern** sidesteps the problem.

### The outbox flow

```text
Step 1 (in one DB transaction):
  ┌──────────────────────────────┐
  │ INSERT INTO Orders (...)       │
  │ INSERT INTO Outbox (msg)       │  ← business write + message in same TX
  └──────────────────────────────┘

Step 2 (background relay, separate process or BackgroundService):
  ┌──────────────────────────────┐
  │ SELECT ... FROM Outbox WHERE  │
  │   NOT processed                │
  │ FOR EACH:                      │
  │   publish to queue             │
  │   mark processed               │
  └──────────────────────────────┘
```

The transaction guarantees atomicity. Either both rows commit or neither does. The relay is a separate concern — it can crash, be restarted, lag behind, all without losing messages or causing inconsistency.

### "Mark processed" — at-least-once guarantee

The relay's loop is:

```
1. Read pending message.
2. Publish to queue.
3. Mark processed.
```

What if the process crashes between 2 and 3? The message was delivered (the queue accepted it), but the DB still says "pending". Next run, we publish it **again** — the queue gets a duplicate.

This is the **at-least-once** semantic. You cannot do better with this architecture; the alternative (mark first, then publish) gives at-most-once with possible loss, which is usually worse.

The cure: **idempotent consumers**. Each message has a stable `Id`; the consumer maintains a "have I processed this Id?" set and ignores duplicates. The kata's `OutboxMessage.Id` (a `Guid`) is the dedup key.

```csharp
// Consumer side:
public async Task HandleAsync(OrderPlacedMessage msg, CancellationToken ct)
{
    if (await _seenStore.ContainsAsync(msg.Id, ct)) return;   // dedup
    await DoWorkAsync(msg, ct);
    await _seenStore.AddAsync(msg.Id, ct);
}
```

### Retries and the dead-letter queue

A transient failure (network blip, downstream restarting) shouldn't kill the message. Retry. But unlimited retries on a poison message wedge the relay forever.

The pattern:

```text
For each message:
  retry_count = 0
  while retry_count < MAX:
    try publish → success → mark processed → next message
    catch transient → increment retry_count, sleep with backoff, try again

  if retry_count == MAX:
    move to DLQ → mark processed → next message
```

The **DLQ** is a separate table / queue that holds permanently-failed messages. Operators inspect it, fix the underlying issue (bad payload, schema mismatch), and replay manually. The point: failed messages don't block healthy ones.

The kata's `Permanent_failure_after_max_retries_moves_to_dead_letter_queue` test covers this — after 3 retries on a never-recovering publisher, the message lands in `relay.DeadLetter` and stops blocking.

### Backoff between retries

Naive: retry immediately. Bad — hammers a flaky downstream that just needs a moment.

Better: exponential backoff with jitter.

```text
attempt 1:  delay = 1s
attempt 2:  delay = 2s ± 500ms jitter
attempt 3:  delay = 4s ± 1s jitter
...
```

Polly v8's `RetryStrategyOptions { BackoffType = DelayBackoffType.Exponential, UseJitter = true }` does this. For a custom outbox, store the next retry time in the row:

```sql
UPDATE Outbox
SET RetryCount = RetryCount + 1,
    NextAttemptAt = SYSDATETIME() + (POWER(2, RetryCount) * INTERVAL '1' SECOND)
WHERE Id = @id;
```

The relay reads `WHERE NextAttemptAt <= SYSDATETIME()`.

### Failure modes the outbox doesn't solve

- **Message ordering across messages**: outbox doesn't preserve global order. If "OrderPlaced" must arrive before "OrderShipped", you need ordered delivery (Kafka partition keys, sequenced consumers).
- **Cross-aggregate transactions**: you've made one aggregate atomic; coordinating across aggregates is a saga's job.
- **Infinite retry loops on poison messages**: bounded by the DLQ. But monitoring DLQ growth is on you.
- **Replay after a long outage**: when the queue has been down for 4 hours, the outbox has 4 hours of backlog to drain. The relay must handle the burst — bounded throughput, prioritisation.

### When you don't need an outbox

- **Same-service consumer**: if the publisher and consumer are in the same process and the consumer doesn't need durability, just call the method directly.
- **Best-effort messaging**: analytics events, click tracking — losing a few is acceptable. Direct publish.
- **Strong distributed transactions available**: SQL + Service Broker, or 2PC with XA — same-DB queue lets you skip the relay. Rare in modern systems.

### Operational implications

The outbox makes you operate **two** subsystems: the business writes and the relay. You must:

- Monitor the relay's lag (oldest pending message age).
- Alert when the relay falls behind (e.g., > 5 minutes of backlog).
- Watch DLQ growth and fix root causes.
- Re-key after replays — when you backfill old messages, downstream may dedupe based on id and skip them.

In return, you get exactly-once-effective semantics (at-least-once delivery + idempotent consumer = effectively once).

### Tools that implement this for you

- **MassTransit** (C#): full saga + outbox + transactional store integration.
- **Wolverine** (C#): JasperFx's outbox built into messaging primitives.
- **Hangfire**: background job processor; each enqueued job is its own outbox entry.
- **Debezium**: change-data-capture; reads the DB write-ahead log directly. Different shape but solves the same problem at the infrastructure layer.

For a custom outbox, the kata's pattern is roughly what you'd build — table + relay + retry + DLQ.

## Tradeoffs

- **Outbox + idempotent consumer = effectively once.** Industry-standard reliable messaging shape.
- **Latency cost**: messages take ms-to-seconds to leave the outbox. Fine for events; bad for synchronous request/response.
- **Storage cost**: outbox table grows; needs purging policy (delete processed > N days).
- **Complexity**: two subsystems to operate vs one. Worth it for any non-trivial messaging.
- **DLQ requires human judgment**: the operator must decide replay vs discard vs schema-fix.

## Alternatives

1. **Change Data Capture (Debezium, SQL Server CDC)** — the DB itself emits change events. No outbox table needed. Right when you can't modify the writing service.
2. **Transactional outbox via the queue's own DB** (Service Broker, AMQP exchange-with-DB) — rare; queue and DB share storage. Simpler but vendor-specific.
3. **Two-phase commit (XA)** — distributed transaction across DB + queue. Slow, fragile, mostly retired.
4. **Direct event publish + accept loss** — for low-stakes events (analytics, click tracking).
5. **Inbox pattern** (mirror) — consumer side; persists incoming messages before processing for at-least-once with dedup.

## Follow-up Questions

- Why does the outbox table grow? How do you bound it?
- A message has been retried 1000 times and still fails. What's the operator playbook?
- How do you preserve message order with an outbox? (Hint: per-aggregate sequence number; one consumer per partition.)
- How do you prevent two relay instances from picking up the same message? (Row-level lock, `FOR UPDATE SKIP LOCKED` in Postgres.)
- The downstream consumer suddenly starts seeing duplicates. What changed? (Replay; the consumer's dedup state was wiped or never existed.)

## Common Mistakes

- **Save then publish without a transaction** — the original broken pattern. Lose messages on partial failure.
- **No DLQ** — poison messages clog the queue forever; healthy traffic blocked.
- **No bounded retries** — relay loops infinitely; downstream slammed.
- **No idempotency on the consumer** — at-least-once + non-idempotent = duplicate orders, double charges.
- **Single relay instance with no scale-out plan** — the relay becomes a bottleneck under burst.
- **Mark processed before publish** — at-most-once; messages lost on partial failure.
