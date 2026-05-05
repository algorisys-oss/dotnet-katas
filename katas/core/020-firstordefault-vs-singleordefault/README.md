---
id: core/020-firstordefault-vs-singleordefault
title: "FirstOrDefault vs SingleOrDefault — what each one promises and when to use which"
topic: core
subtopic: linq
difficulty: junior
companies: []
tags: [linq, firstordefault, singleordefault, semantics]
estimated_minutes: 12
---

## Problem

Beginner LINQ question:

> "What is the difference between `FirstOrDefault()` and `SingleOrDefault()` in LINQ?"

Both return `null` (or `default(T)`) when no match. So when do you pick which? Build a small `User` lookup that uses each correctly, and show the failure mode if you swap them.

## Clarifying Questions

- Do you expect **at most one** match (primary key, unique email) or **possibly many** (filter by status)?
- Is "zero matches" a normal outcome or a bug?
- Are we querying `IEnumerable<T>` (in-memory) or `IQueryable<T>` (database)? Both behave the same for these semantics, but DB cost differs.

## Solution

```csharp
// FirstOrDefault — first match, or null. Doesn't care about uniqueness.
public static User? FirstActiveByEmail(IEnumerable<User> users, string email) =>
    users.FirstOrDefault(u => u.Active && u.Email == email);

// SingleOrDefault — at-most-one match, or null. THROWS if more than one.
public static User? SingleActiveByEmail(IEnumerable<User> users, string email) =>
    users.SingleOrDefault(u => u.Active && u.Email == email);

// First / Single — non-default variants.
// First   throws on zero matches.
// Single  throws on zero AND on multiple matches.
```

## Walkthrough

The four methods differ on two axes: "what if zero?" and "what if many?":

```text
                Zero matches       Multiple matches
─────────────  ─────────────────  ─────────────────────────────
First          throws             returns the first one
FirstOrDefault returns default    returns the first one
Single         throws             throws (asserts uniqueness)
SingleOrDefault returns default   throws (asserts at-most-one)
```

The interview-killer insight: **`Single*` enforces an invariant**. It says "I expect this to be unique; if it isn't, I want to know now (loudly), not silently get the first one and corrupt my downstream logic."

### When to use `FirstOrDefault`

You're scanning a collection that may contain duplicates, and "the first one" is what you want — typically because:

- The list is sorted by priority and you want the highest-priority match.
- You don't care which specific one, just that at least one matched.
- Performance matters: `First` short-circuits on the first match; `Single` walks the entire collection to assert uniqueness.

```csharp
// "Pick any free slot."
var available = slots.FirstOrDefault(s => !s.Booked);
```

### When to use `SingleOrDefault`

You believe the source has *at most one* match, and you want the runtime to confirm it. Typical cases:

- Lookup by primary key in a database.
- Lookup by a column with a unique index.
- Domain invariants ("at most one open transfer per account").

```csharp
// User has at most one active account by definition.
var account = accounts.SingleOrDefault(a => a.UserId == userId && a.Active);
```

If the data violates that uniqueness — say a bug elsewhere created two active accounts for one user — `SingleOrDefault` throws `InvalidOperationException("Sequence contains more than one matching element")`. That's the *correct* behaviour. You'd rather see an exception in logs than have the code silently pick one of two and mask a data corruption.

### When to use `First` (no OrDefault)

When zero matches is itself a bug. Pre-condition is: we know this exists.

```csharp
// We just inserted this user and re-read to get the DB-assigned Id.
var fresh = db.Users.First(u => u.Email == newEmail);   // throws if missing
```

### When to use `Single` (no OrDefault)

When exactly-one is a precondition. Both zero and many are bugs.

```csharp
var config = db.SystemConfig.Single();   // there's exactly one row
```

### EF Core / IQueryable behaviour

For database queries, both `First*` and `Single*` translate to SQL:

- `FirstOrDefault` → `SELECT TOP 1 ... ORDER BY ...`
- `SingleOrDefault` → `SELECT TOP 2 ... ` (then asserts result count ≤ 1 client-side)

So `Single` costs slightly more — it pulls 2 rows to verify uniqueness. Negligible per query, but worth knowing.

The `Single` variants in EF Core also issue an order-by-primary-key automatically when no `OrderBy` is supplied, to keep the result deterministic.

### Common bug pattern

```csharp
// Bug: developer used FirstOrDefault but the data has duplicates that shouldn't exist.
var account = accounts.FirstOrDefault(a => a.UserId == userId);

// Months later, a corrupt dataset has two accounts for user 42. The code picks
// account A. Account B's balance becomes invisible. Customer complains. You
// debug for two days because the code "looks fine".

// With SingleOrDefault, the exception fires the moment the second account exists.
// Stack trace points at this exact line. Fix is obvious.
```

The principle: **let invariants throw**. If your code assumes uniqueness, encode that assumption in the LINQ method, not just in your head.

### Performance

For 1M items where the match is at index 5:

- `First` / `FirstOrDefault`: 5 iterations.
- `Single` / `SingleOrDefault`: 1M iterations (must verify no other matches).

So `Single*` is slower when matches are early in a long sequence. Acceptable for clarity; problematic only in tight loops.

For database queries the difference is one extra row fetched (TOP 2 vs TOP 1) — practically zero.

## Tradeoffs

- **`Single*` documents intent.** Reading `SingleOrDefault` tells the reader "this is expected to be unique" — without you adding a comment.
- **`Single*` enforces it at runtime.** Asserts > comments.
- **`First*` is faster** for "any match will do".
- **For ordered results, always combine with `OrderBy` first**. Without it, "first" depends on insertion / hash order which may change.

## Alternatives

1. **`Find` (`List<T>.Find`)** — list-only, equivalent to `FirstOrDefault` on the same predicate. No LINQ overhead.
2. **`TryGetValue` on `Dictionary<K,V>`** — when looking up by exact key, dictionary is O(1) vs LINQ's O(n).
3. **`Any(predicate)` for boolean** — when you only need "does at least one match exist?". Cheaper than `FirstOrDefault(predicate) is not null`.
4. **`Where(predicate).ToList()`** — when you actually want all matches.

## Follow-up Questions

- What does `default(T)` actually return for value types and reference types?
- Why does `Single` walk the *entire* sequence even if the second match would already prove non-uniqueness? (Hint: it doesn't — it stops at the second match.)
- For an `IQueryable` against EF Core, what SQL does each method generate?
- What's the difference between `Find` and `FirstOrDefault` on `List<T>`? (Find is List-specific; FirstOrDefault is LINQ on `IEnumerable`.)
- A code review note: replacing `FirstOrDefault` with `SingleOrDefault` is a behaviour change. When would it break?

## Common Mistakes

- Using `FirstOrDefault` for "lookup by primary key" — silently masks duplicate-key bugs.
- Using `Single` (no `OrDefault`) when zero matches is normal — fails on every "no result" case.
- Replacing `FirstOrDefault` with `Single` in a refactor without checking uniqueness invariants — production now throws on existing duplicate data.
- `dict.Values.FirstOrDefault(...)` — when you actually want `dict.TryGetValue(key, out var v)`.
- `list.FirstOrDefault() == null` — works for reference types, fails the obvious way for `int` (returns `0` for both "no match" and "first item is 0"). Use `Any` first, or move to `FirstOrDefault<T?>`.
