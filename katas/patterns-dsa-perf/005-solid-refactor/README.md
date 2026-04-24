---
id: patterns-dsa-perf/005-solid-refactor
title: "Here's a 200-line CheckoutService. Refactor it by SRP + OCP without changing behaviour"
topic: patterns-dsa-perf
subtopic: design
difficulty: mid
companies: [Paytm, Infosys, TCS]
tags: [solid, srp, ocp, refactor, dependency-injection]
estimated_minutes: 30
---

## Problem

The interviewer hands you a `CheckoutService` that does everything: validates the cart, calculates discounts (loyalty, coupon, seasonal), calculates tax (by region), talks to a payment gateway, writes the order to DB, sends an email, logs to Slack.

You are asked to:

1. Walk through what's wrong with the class in SOLID terms.
2. Refactor to extract concerns. Name each extracted interface and class.
3. Add a new "bulk-buy" discount rule *without modifying the discount calculator* — show OCP in practice.
4. Where does the refactor stop paying off? Don't over-engineer — pick a concrete stopping line.

## Clarifying Questions

- Is there test coverage? (Refactoring untested code means pinning characterization tests first.)
- Which behaviours must stay observable / identical? (Log format, email content, exact tax precision.)
- Are we solving for readability, testability, or extensibility? Different stopping lines for each.
- Is there a deadline? Over-engineering is the most common failure mode in this interview.

## Solution

Extract four collaborators plus a thin orchestrator:

```csharp
// 1. Validation
public interface ICartValidator
{
    ValidationResult Validate(Cart cart);
}

// 2. Pricing — SRP for discount+tax; OCP for adding rules
public interface IDiscountRule
{
    decimal Apply(Cart cart, decimal runningTotal);
}

public interface IPricingCalculator
{
    decimal Calculate(Cart cart); // delegates to rules + tax provider
}

// 3. Payment
public interface IPaymentGateway
{
    Task<PaymentResult> ChargeAsync(decimal amount, PaymentMethod method, CancellationToken ct);
}

// 4. Side-effects
public interface IOrderRepository { Task SaveAsync(Order order, CancellationToken ct); }
public interface IOrderNotifier  { Task NotifyAsync(Order order, CancellationToken ct); }

// Orchestrator — small, dependency-injected, does no work itself
public sealed class CheckoutService
{
    private readonly ICartValidator _validator;
    private readonly IPricingCalculator _pricing;
    private readonly IPaymentGateway _payment;
    private readonly IOrderRepository _repo;
    private readonly IOrderNotifier _notifier;

    public CheckoutService(
        ICartValidator validator,
        IPricingCalculator pricing,
        IPaymentGateway payment,
        IOrderRepository repo,
        IOrderNotifier notifier)
    {
        _validator = validator;
        _pricing = pricing;
        _payment = payment;
        _repo = repo;
        _notifier = notifier;
    }

    public async Task<CheckoutResult> CheckoutAsync(Cart cart, PaymentMethod method, CancellationToken ct = default)
    {
        var v = _validator.Validate(cart);
        if (!v.IsValid) return CheckoutResult.Rejected(v.Error);

        var total = _pricing.Calculate(cart);
        var paid = await _payment.ChargeAsync(total, method, ct);
        if (!paid.Success) return CheckoutResult.PaymentDeclined(paid.Reason);

        var order = new Order(cart, total, paid.TransactionId);
        await _repo.SaveAsync(order, ct);
        await _notifier.NotifyAsync(order, ct);
        return CheckoutResult.Confirmed(order);
    }
}
```

OCP in action — add `BulkBuyDiscount` as a new `IDiscountRule`:

```csharp
public sealed class BulkBuyDiscount : IDiscountRule
{
    public decimal Apply(Cart cart, decimal runningTotal) =>
        cart.TotalItems >= 10 ? runningTotal * 0.95m : runningTotal;
}

// Registered in DI — the pricing calculator iterates rules; no existing code changed.
services.AddScoped<IDiscountRule, LoyaltyDiscount>();
services.AddScoped<IDiscountRule, CouponDiscount>();
services.AddScoped<IDiscountRule, SeasonalDiscount>();
services.AddScoped<IDiscountRule, BulkBuyDiscount>();       // ← new, no edits elsewhere
```

## Walkthrough

**What the original violates.**

- **SRP (Single Responsibility).** Five reasons to change in one class: pricing algorithm, tax law, payment provider, persistence schema, notification channel. Every stakeholder writes to the same file.
- **OCP (Open/Closed).** Adding a discount rule means editing `CheckoutService.CalculateDiscount()`. Re-running every test. Merge conflicts with whoever added last month's rule.
- **DIP (Dependency Inversion).** Concrete `SendGrid`, `StripeClient`, `SqlOrderRepo` news'd inside the method. Nothing is mockable.
- **LSP / ISP.** Not the dominant problem here; mention if the interviewer asks.

**Refactor order.** Extract the easiest-to-isolate concern first, usually the side-effect boundaries: persistence and notification. Then the value-calculator: pricing. Then payment. The orchestrator is what's left — ideally short enough to fit on a screen.

```text
Before:                          After:
┌─────────────────────┐          ┌─────────────────────┐
│  CheckoutService    │          │  CheckoutService    │  (orchestrator, ~30 LOC)
│  ├─ validate        │          └─┬─┬─┬─┬─┬───────────┘
│  ├─ discount        │            │ │ │ │ │
│  ├─ tax             │            │ │ │ │ └─► IOrderNotifier
│  ├─ charge payment  │            │ │ │ └──► IOrderRepository
│  ├─ save to DB      │            │ │ └────► IPaymentGateway
│  └─ email customer  │            │ └──────► IPricingCalculator ← many IDiscountRule
└─────────────────────┘            └────────► ICartValidator
```

**OCP for discount rules.** The trick is to close the *calculator* over the *rule* abstraction. `IPricingCalculator` iterates an `IEnumerable<IDiscountRule>` injected by DI. To add a rule, you add a class and register it. Existing code is *closed* to change but *open* to extension.

**The orchestrator is the "policy" class.** It knows the order of operations (validate → price → charge → persist → notify) but none of the implementations. Policy lives in one place; mechanism is scattered across implementations. Tests of `CheckoutService` mock all five collaborators and verify the *sequence*, not the mechanism. Tests of each collaborator verify its own mechanism in isolation.

## Tradeoffs

- **Number of interfaces.** Five is right for this problem. One interface per concern you need to swap or mock. Don't create `ICheckoutService` just because DI prefers interfaces — if there's only one implementation forever, you're adding indirection without the extensibility win.
- **`IEnumerable<IDiscountRule>` injection.** DI containers resolve a collection from all registered implementations. Order of application matters — either enforce via a `Priority` property on the rule, or register in a deterministic order. Don't rely on registration order.
- **Orchestrator knows too much?** Only the happy-path sequence. If one step introduces branch logic (e.g., "if risk-score > X, also call Y"), that's new policy — *another* class, `RiskyCheckoutService`, not a flag inside the orchestrator.
- **Over-engineering signal.** If an interface has one implementation, one mock, and one caller — delete it. Concrete class is fine.

## Alternatives

1. **Decorator pattern** for cross-cutting concerns: `LoggingPaymentGateway` wraps the real one, adds logs around `ChargeAsync`. Keeps the core code uncluttered.
2. **Mediator + Commands** (MediatR-style): `CheckoutCommand` dispatched to a single handler; pipeline behaviors around it. Powerful; easily over-used.
3. **Saga / workflow engine** (Elsa, Temporal, Azure Durable) for checkout flows that must survive restarts, compensate, wait on external triggers. Justified when the orchestrator is genuinely async across hours/days.
4. **Transaction Script** (Fowler) — sometimes a 200-line method is *right*. For a one-off batch job that runs nightly and no one will extend, SRP/OCP overhead pays nothing back. Ship the transaction script.

## Follow-up Questions

- How would you test `CheckoutService` end-to-end without hitting Stripe, the DB, or SendGrid? Enumerate the fakes.
- If `IDiscountRule.Apply` starts needing `Task<decimal>` (external API lookup), how does the refactor handle it?
- Show how a `Decorator` could add idempotency to `IPaymentGateway` without the orchestrator knowing.
- Which SOLID letter is most commonly over-applied? Which is most often skipped? Justify your answer from this refactor.
- Where would you draw the line for "enough refactor"? Give a concrete stopping rule.

## Common Mistakes

- Extracting every line into a separate class with its own interface. `ICustomerLookupService`, `IAddressFormatterService`, `IOrderIdGenerator` — tests become mock jungles, the domain model is unreadable.
- "Refactoring" by moving code between files without changing its shape. Nothing got testable; the blast radius is still one `edit` per rule.
- Marker interfaces (`IHaveDiscount`, `IMaybeTaxable`) — SOLID doesn't mean "one interface per adjective".
- Creating the 5 interfaces and then making one concrete implementation consume all five directly (god class with DI). The orchestrator's job is coordination, not re-aggregation.
- Shipping the refactor with no tests locked in, expecting the behaviour not to drift. Pin behaviour with characterisation tests before you touch a line.
