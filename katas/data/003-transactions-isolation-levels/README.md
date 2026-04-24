---
id: data/003-transactions-isolation-levels
title: "Two customers click Buy on the last seat at the same moment. Both succeed. What isolation level would have saved you?"
topic: data
subtopic: transactions
difficulty: senior
companies: [Razorpay, Microsoft, Amazon]
tags: [transactions, isolation, read-committed, snapshot, serializable]
estimated_minutes: 30
---

## Problem

```csharp
using var tx = db.Database.BeginTransaction();

var seat = db.Seats.Single(s => s.ShowId == showId && !s.Booked);
seat.Booked = true;
db.SaveChanges();

tx.Commit();
```

Two customers run this concurrently against a show that has exactly one unbooked seat. Both transactions commit. Both customers have tickets.

1. What isolation level was in effect, by default, on SQL Server? On PostgreSQL? On MySQL (InnoDB)?
2. What isolation level would have prevented the double-booking? Explain the *mechanism*.
3. Rewrite the code so it's correct on read-committed (the common default) without changing isolation.
4. When is `Serializable` the wrong choice?

## Clarifying Questions

- Which database and version? Isolation semantics differ — especially "read committed snapshot" on SQL Server.
- Is this a high-contention hot path (one seat, many buyers) or low-contention (many seats, occasional clash)?
- Can we add an explicit lock hint, or does the ORM / framework fight it?
- Is there an external side effect (payment charge, email)? That changes the idempotency story.

## Solution

Option 1 — **`SELECT ... FOR UPDATE`** (PostgreSQL, MySQL) / **`WITH (UPDLOCK, ROWLOCK)`** (SQL Server) inside a transaction:

```csharp
using var tx = db.Database.BeginTransaction();

var seat = db.Seats
    .FromSqlInterpolated($@"
        SELECT * FROM Seats
        WHERE ShowId = {showId} AND Booked = 0
        FOR UPDATE")   // PG/MySQL syntax
    .Single();

seat.Booked = true;
db.SaveChanges();
tx.Commit();
```

The first transaction holds a row lock; the second waits. When the second resumes and re-reads, the row is booked → no seat found → user-visible "sold out".

Option 2 — **`UPDATE ... WHERE Booked = 0`** with row count check (no locking hints required):

```csharp
var affected = db.Seats
    .Where(s => s.ShowId == showId && !s.Booked)
    .Take(1)
    .ExecuteUpdate(s => s.SetProperty(p => p.Booked, true)
                         .SetProperty(p => p.BookedBy, userId));
if (affected == 0) throw new SoldOut();
```

This is the cleanest answer on modern EF (7+). Database handles the race with its own row-level locks; no manual transaction at all.

Option 3 — **raise isolation to `Serializable` / `Snapshot`** and retry on conflict. Discussed in Walkthrough.

## Walkthrough

Default isolation levels by engine:

| DB                 | Default                 | What it prevents                           | Doesn't prevent                         |
| ------------------ | ----------------------- | ------------------------------------------ | --------------------------------------- |
| SQL Server         | Read Committed          | Dirty reads                                | Non-repeatable reads, phantoms, lost updates |
| PostgreSQL         | Read Committed          | Dirty reads                                | Non-repeatable reads, phantoms          |
| MySQL (InnoDB)     | Repeatable Read         | Dirty reads, non-repeatable reads          | Phantoms (mostly), lost updates in some forms |
| SQL Server (RCSI)  | Read Committed Snapshot | Dirty reads, readers-block-writers         | Same writes-phantoms                    |

**The race in read-committed.** Both transactions read the same unbooked seat row (snapshot or shared lock released after each read). Both go into the application code with "seat is unbooked in my view". Each writes `Booked = true`. Neither sees the other's update because committed data check only happens on reads, not on writes. Two commits, both succeed.

```text
Timeline (two concurrent tx on one seat row):

t=0   T1: SELECT seat WHERE Booked=0 → row = (id=17, Booked=0)  (lock released)
t=1   T2: SELECT seat WHERE Booked=0 → row = (id=17, Booked=0)  (lock released)
t=2   T1: UPDATE seat SET Booked=1  (row-level X lock, write log)
t=3   T1: COMMIT                     (lock released)
t=4   T2: UPDATE seat SET Booked=1  (row-level X lock acquired; row state = Booked=1 in T2's view)
t=5   T2: COMMIT                     (no conflict detected at read-committed)

Both transactions committed. The seat is booked "twice" from the app's perspective.
```

**Why `SELECT ... FOR UPDATE` fixes it.** The first SELECT takes an exclusive row lock that persists until the transaction ends. The second SELECT blocks until T1 commits, then re-reads the row — which now has `Booked = 1` and doesn't match the filter. Classic pessimistic concurrency.

**Why `UPDATE ... WHERE` is better.** Database atomicity gives you the check and update in one statement. The row-level lock is automatic. No manual transaction, no explicit hint, no risk of "I forgot to start a transaction". Portable across engines. EF's `ExecuteUpdate` emits exactly this shape.

**`Snapshot` / `Serializable` isolation.** Under snapshot (SQL Server RCSI; PG's `REPEATABLE READ`), each transaction sees a consistent snapshot of the DB at start. T2's `UPDATE` detects that the row it's trying to modify was updated by T1 after T2's snapshot, throws a serialisation error, and you retry. Under `Serializable`, the engine enforces that the set of transactions could have been run sequentially — anything that would break that throws. Costly, but semantically correct.

```text
Cost comparison (throughput in a hot contention loop):

EXECUTE_UPDATE / atomic UPDATE:       fastest — no tx, no retry loop
SELECT_FOR_UPDATE + UPDATE:           fast — pessimistic lock, waits bound by txn length
SERIALIZABLE with retry:              slower — OCC-style, thrashes under high contention
READ_COMMITTED + "trust me":          fastest, wrong
```

**Where EF's row-version column (optimistic concurrency) helps.** If the row has a `RowVersion byte[]` or `xmin` (PG), EF emits `UPDATE ... WHERE Id = @id AND RowVersion = @old`. If zero rows update, `DbUpdateConcurrencyException`. That's the retry-loop variant without changing isolation. See `data/005-optimistic-concurrency`.

## Tradeoffs

- **`ExecuteUpdate` with WHERE clause** is the best-of-both: atomic, portable, no special isolation. Downside: no domain logic can run between read and write (no "calculate price based on current state then persist"). When you need logic in the middle, go to `FOR UPDATE` or optimistic concurrency.
- **`FOR UPDATE`** is readable, pessimistic. Under high contention waits can pile up; a long transaction can lock the row for everyone else. Keep the transaction short.
- **`Serializable`** is semantically strongest but costly. Engines either lock heavily (2PL) or return serialisation errors (MVCC) — your retry loop becomes the throughput limit. Fine for 1-5% of traffic; dangerous as default.
- **Read Committed Snapshot** on SQL Server is almost free to enable and cures most readers-block-writers pain. Enable it unless you have a specific reason not to.

## Alternatives

1. **Application-level queue.** Route seat-booking requests to a single worker that serialises them. Eliminates DB contention, introduces a point of failure. Works for moderate throughput (Kafka / SQS + consumer).
2. **Sharded counter + reservation.** Pre-allocate seats into a distributed cache (Redis) with atomic DECR; persist the booking asynchronously. Wins on throughput; loses strict durability guarantees until reconciled.
3. **Saga with compensation.** Book optimistically, charge payment, detect conflicts in reconciliation, refund if lost. Used in real ticketing systems where the cost of a hold is measured in customer experience.
4. **Two-phase commit across services.** Almost always the wrong answer — coordinator failure leaves partial state. Mentioned so you can explicitly reject it.

## Follow-up Questions

- What's the difference between Repeatable Read and Snapshot for a write that touches rows the reader already saw?
- Under PostgreSQL `REPEATABLE READ`, what does a SELECT see if another tx inserted a row that matches the WHERE clause after the first tx started?
- Show a scenario where `SELECT ... FOR UPDATE` causes a deadlock. How do you prevent it?
- EF Core's `TransactionScope` vs `IDbContextTransaction` — when does each matter?
- Explain "write skew" with a concrete example. Which isolation level fixes it?

## Common Mistakes

- Assuming BEGIN TRANSACTION alone prevents races. It doesn't at read-committed or lower.
- Wrapping the whole HTTP request in a single `TransactionScope` to "be safe". Long-held locks, increased deadlocks, silent degradation.
- Using `Serializable` for the one endpoint you care about and nothing else. Works until a batch job outside that isolation introduces a write skew.
- Re-reading in a catch block "to get the latest" — still races with yet another writer. Use `WHERE row_version = @old` or `FOR UPDATE`.
- Believing `DbContext.Database.BeginTransaction()` changes isolation level by default. It uses the connection's current isolation (usually Read Committed).
