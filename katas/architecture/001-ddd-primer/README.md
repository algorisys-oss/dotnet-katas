---
id: architecture/001-ddd-primer
title: "Domain-Driven Design — value objects, entities, aggregates, bounded contexts"
topic: architecture
subtopic: ddd
difficulty: senior
companies: []
tags: [ddd, value-object, aggregate, bounded-context, architecture]
estimated_minutes: 30
---

## Problem

Architect-level interview questions, all in one kata:

1. **What is Domain-Driven Design?** What are Bounded Contexts, Aggregates, and Value Objects?
2. **When should you NOT use DDD?**

Build a tiny e-commerce domain that exercises the ideas:

- `Money`, `EmailAddress` — Value Objects.
- `Customer` — Entity (identity-based).
- `Order` + `OrderItem` — Aggregate (root + child entities + invariants).

## Clarifying Questions (architect-level)

- Is the domain **complex** (many rules, evolving terminology) or **CRUD-shaped**? DDD pays off in the first; over-engineers the second.
- Is there a **domain expert** the team can talk to weekly? DDD requires the *ubiquitous language* to come from the business, not the developers.
- Are there **multiple subdomains** with different terminology? (e.g., "Order" means different things in Sales, Billing, Shipping.) Bounded contexts sort this.
- Is the project **scoped to last years**, with multiple teams? DDD's investment costs payback over time and across teams.

## Solution

```csharp
// Value Object — immutable, equal-by-value, encapsulates rules.
public sealed record Money(decimal Amount, string Currency)
{
    public Money Add(Money other)
    {
        if (Currency != other.Currency) throw new InvalidOperationException("Mixed currencies");
        return new Money(Amount + other.Amount, Currency);
    }
}

// Entity — has identity. Equal by Id.
public class Customer
{
    public int Id { get; }
    public EmailAddress Email { get; private set; }
    public string Name { get; private set; }
    // ...
    public override bool Equals(object? obj) => obj is Customer c && Id == c.Id;
}

// Aggregate Root — owns invariants for the cluster.
public class Order
{
    private readonly List<OrderItem> _items = new();
    public IReadOnlyList<OrderItem> Items => _items;     // expose read-only

    public void AddItem(string productCode, int qty, Money price) { /* enforce rules */ }
    public Money Total() { /* aggregate computation */ }
    public void Submit() { /* state transition with invariants */ }
}
```

## Walkthrough

### Value Objects — equality without identity

A **Value Object** represents a concept defined entirely by its values. Two instances with the same values are interchangeable.

Examples from real domains:

- `Money(amount, currency)` — ₹100 INR is ₹100 INR, no matter where it came from.
- `EmailAddress("priya@example.com")` — same email regardless of which user object holds it.
- `DateRange(from, to)` — a January week is a January week.
- `Address(line1, line2, city, postalCode)` — two identical addresses are "the same address".

Properties of a good value object:

- **Immutable** — once constructed, never changes. Operations return new instances (`a.Add(b)` returns a new `Money`).
- **Self-validating** — the constructor rejects invalid states. You can never have an `EmailAddress` without a `@`.
- **Equal by value** — overrides `Equals` / `GetHashCode` (or use `record` to get it for free).

In C# 9+, `record` (or `record struct`) gives all this in one keyword. Use them by default for VOs.

**The interview anti-pattern**: passing `(decimal amount, string currency)` separately as method parameters. The two are conceptually one thing — bundle them into `Money`. This is "Primitive Obsession" — DDD's term for letting strings and ints leak across boundaries instead of using rich types.

### Entities — identity over time

An **Entity** has a stable identity that survives attribute changes. A customer is the same customer whether they update their email or their name. The identity (the `Id`) is the source of truth.

Properties:

- **Has an Id** (often database-assigned, but conceptually domain-owned).
- **Mutable**, but state changes go through methods that enforce rules (`customer.ChangeName(...)`).
- **Equal by Id** — two `Customer(1, "Alex")` instances are the same customer; two `Customer(1, "Alex")` and `Customer(2, "Alex")` are not.

The kata's `Customer` overrides `Equals` to use only `Id`. That matters for collections — a `HashSet<Customer>` should dedupe by identity, not by attributes.

### Aggregates — consistency boundaries

An **Aggregate** is a cluster of entities and value objects that are treated as one for the purpose of data changes. The cluster has a single root (the **Aggregate Root**) — outside code can only reference the aggregate through its root.

The kata's example:

```text
Order (Aggregate Root)
  ├── OrderItem (entity, lives only inside Order)
  ├── ShippingAddress (value object)
  └── Status (value object enum)
```

Outside code never holds a reference to `OrderItem` directly — only via `order.Items`. This is the **Aggregate Boundary**.

Why does this matter?

1. **Invariants are local.** "Order total = sum of item totals" is enforced by `Order.Total()`. No other code can violate it because no other code can mutate items directly.

2. **Transactional consistency.** When you save an aggregate, you save the whole cluster atomically. Partial updates aren't possible.

3. **Fewer locks, fewer races.** Modifications go through one entry point. Concurrent edits compete on the aggregate, not on its leaves.

4. **Domain model survives refactors.** Renaming `OrderItem` → `LineItem` changes one file's worth of code, not 50 callers.

The rule of thumb: **Reference other aggregates by Id, not by reference.** An `Order` should not hold a `Customer` object; it holds a `CustomerId`. If you need the customer, ask the customer's repository.

```csharp
// Wrong — Order's aggregate now spans Customer.
public class Order
{
    public Customer Customer { get; set; }   // creates a giant aggregate
}

// Right — Order references customer by id.
public class Order
{
    public int CustomerId { get; }
}
```

### Bounded Contexts — different "Order" in different places

A **Bounded Context** is the scope where a model and its terminology are valid. The same word can mean different things in different contexts:

```text
Sales context:                Billing context:                Shipping context:
─────────────                  ────────────────                ─────────────────
Order =                       Invoice =                       Shipment =
  Customer + items              total payable                   tracking number
  cart-shaped                   tax-shaped                      logistics-shaped
  open / submitted              outstanding / paid              dispatched / delivered
```

In a non-DDD codebase, you'd have one `Order` class with 50 properties trying to satisfy all three contexts. It's incoherent — a Sales developer sees billing fields they never use; a Billing developer can't change anything without breaking Sales.

In DDD, each bounded context has **its own Order class** (or different name entirely). They communicate via well-defined **context maps**:

- **Anti-Corruption Layer**: a translator that converts another context's model into yours, keeping your model clean.
- **Shared Kernel**: a small subset of common concepts (e.g., `CustomerId`, `Money`) that multiple contexts agree on.
- **Customer/Supplier**: an upstream/downstream relationship where one context publishes events the other consumes.

Bounded contexts often map to **microservices** in modern architectures — but the boundary is conceptual first; the deployment shape is secondary.

### When NOT to use DDD

DDD is investment-heavy. Skip it when:

- **The domain is genuinely simple** — a CRUD admin tool, a static catalogue. Anemic domain models are fine for these; "Customer" is just `(Id, Name, Email)` with no business logic.
- **The team is small (1–3 devs) and the project scope is short** — you'll spend more time on bounded-context arguments than on features.
- **Domain experts aren't available** — DDD's value comes from co-design with someone who knows the business. Without them, you're guessing.
- **The codebase is already shipped and working CRUD-style** — refactoring to DDD is a year-long effort. Only worth it if the existing model can't handle new requirements.

The "tactical" patterns (value objects, aggregates) can be applied piecemeal even outside full DDD adoption. Start there if you're not sure.

### What people get wrong

**Anaemic domain model**: classes with public setters and no behaviour. Logic lives in services. This is "DDD by name only" — you've used the labels but not the principles. The kata's `Order.AddItem` (with rules inside) is the alternative.

**Aggregates that are too big**: trying to make `Customer` an aggregate that contains all their orders, payment methods, addresses. Eventually saving `Customer` saves megabytes; concurrent edits collide on every change. Aggregate scope ≈ "what must be transactionally consistent". Smaller is usually better.

**Cross-aggregate references**: `Order` holds `Customer` reference. Now serialising one means traversing the other. EF Core eagerly loads the world. Stick with `CustomerId`.

**Generic repositories with DDD**: `IRepository<Order>` over EF is the anti-pattern. Per-aggregate repositories with intent-named methods (`GetByIdWithItems`) are right. See [patterns-dsa-perf/023](../../patterns-dsa-perf/023-repository-pattern-critique).

## Tradeoffs

- **DDD pays off when the domain is the hard part.** It pays nothing when the work is "wire up CRUD over a known schema".
- **Tactical patterns (VO, aggregate) are usable independently.** Apply them to specific subdomains; don't rebuild the whole codebase.
- **Bounded contexts justify microservices.** They also justify *not* having microservices — a monolith with internal modules along bounded contexts is often the right shape.
- **Ubiquitous language is the highest-leverage practice.** If your team and the business use the same words for the same things, half the bug categories disappear.
- **DDD without domain experts** is "DDD-shaped code that nobody understands". Worse than CRUD.

## Alternatives

1. **Anaemic / data-driven design** — entity classes are dumb data; logic in services. Right for CRUD-shaped projects.
2. **Functional core, imperative shell** — pure functions over data; effects at the boundary. Different paradigm; partially overlaps with DDD.
3. **Event sourcing** — store events, derive state. Pairs naturally with DDD aggregates that emit domain events.
4. **CQRS** — split read and write models. Often combined with DDD for the write side. See [architecture/002](../002-cqrs-pattern).
5. **Hexagonal / Onion / Clean Architecture** — different *shape* of the same idea: keep domain pure, push tech outward.

## Follow-up Questions

- Why must value objects be immutable? What goes wrong if `Money` had a `SetAmount` method?
- Two services share the concept of "Customer". Do they share a `Customer` class? (No — each has its own; they coordinate via id.)
- An aggregate emits a domain event ("OrderSubmitted"). How does another bounded context react? (Subscribed event handler in the other context.)
- When does `record` not work as a value object? (When you need value semantics with reference-type fields that themselves should be VOs — same rule applies recursively.)
- A 200k-line CRUD codebase wants to "adopt DDD". What's your incremental plan?

## Common Mistakes

- Mutable value objects.
- Calling something a "domain entity" but giving it public setters and no methods.
- Aggregates that span dozens of entities — every save updates everything.
- Direct references between aggregates instead of by-id.
- One `Order` class trying to serve sales, billing, and shipping.
- Building DDD without ever talking to a domain expert.
- Generic repositories paired with DDD — the patterns fight each other.
