---
id: patterns-dsa-perf/018-strategy-factory-patterns
title: "Build a Strategy and a Factory — and explain when each pattern beats a switch"
topic: patterns-dsa-perf
subtopic: design-patterns
difficulty: mid
companies: []
tags: [design-pattern, strategy, factory, di]
estimated_minutes: 20
---

## Problem

Two classic Mid-level interview asks:

1. **Implement the Strategy pattern** with a real example.
2. **Implement the Factory pattern** for creating different notification services (Email, SMS, Push).

Build both. Then answer: when is a `switch` statement actually fine and these patterns are over-engineering?

## Clarifying Questions

- Does the project already use Dependency Injection? If yes, the factory pattern usually collapses into DI registration.
- How many strategies / factory products do we expect — 2, or 20? Affects whether a switch beats classes.
- Is the strategy chosen by user input, by config, or by feature flag?
- Do strategies need state (per-customer rules) or are they pure functions of input?

## Solution

### Strategy

```csharp
public interface IDiscountStrategy
{
    decimal Apply(decimal originalPrice);
}

public class NoDiscount      : IDiscountStrategy { ... }
public class FlatDiscount    : IDiscountStrategy { ... }   // ₹100 off
public class PercentDiscount : IDiscountStrategy { ... }   // 10% off

public class PriceCalculator
{
    private IDiscountStrategy _strategy;
    public PriceCalculator(IDiscountStrategy s) => _strategy = s;
    public void SetStrategy(IDiscountStrategy s) => _strategy = s;
    public decimal Total(decimal price) => _strategy.Apply(price);
}
```

### Factory

```csharp
public enum NotificationKind { Email, Sms, Push }

public static class NotificationFactory
{
    public static INotificationService Create(NotificationKind kind) => kind switch
    {
        NotificationKind.Email => new EmailNotificationService(),
        NotificationKind.Sms   => new SmsNotificationService(),
        NotificationKind.Push  => new PushNotificationService(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
```

## Walkthrough

### Strategy — "interchangeable algorithms"

The core idea: lift "what algorithm to run" out of the consumer and into a separate object. The consumer holds a reference to the strategy interface; the concrete strategy can be swapped at runtime without modifying the consumer.

```text
Without Strategy:                    With Strategy:
class PriceCalculator                class PriceCalculator
{                                    {
    decimal Total(decimal p, ...)       IDiscountStrategy _strategy;
    {                                    decimal Total(decimal p) =>
        if (kind == "flat") ...              _strategy.Apply(p);
        else if (kind == "pct") ...     }
        else if (kind == "none") ...
    }                                  + 3 strategy classes
}                                      (one per algorithm)
```

The trade: 3 small classes versus a long `if/switch`. The benefit: each strategy is independently testable, can carry its own configuration (`new FlatDiscount(100m)`), and adding a fourth strategy (festival 50% off) doesn't touch existing code.

**When is Strategy actually right?**

- The choice is *runtime* — config, user role, A/B test bucket.
- Each branch is **non-trivial** — multiple lines of logic, not a one-liner.
- Branches need **independent state** (festival discount needs a calendar; loyalty discount needs a customer's tier).
- You expect new branches to appear — Open/Closed in action.

**When is a `switch` better?**

- Three lines per branch, no state, won't grow. The switch is more readable than three classes spread across files.
- You're inside a single method that's called once at the boundary — no benefit to factoring.

### Factory — "hide construction, return an interface"

A factory exists to answer "given some discriminator, give me the right object". The discriminator can be an enum, a string config, the result of a feature flag check.

```csharp
public static INotificationService Create(NotificationKind kind) => kind switch
{
    NotificationKind.Email => new EmailNotificationService(),
    NotificationKind.Sms   => new SmsNotificationService(),
    NotificationKind.Push  => new PushNotificationService(),
};
```

The consumer code becomes:

```csharp
var svc = NotificationFactory.Create(NotificationKind.Email);
svc.Send("priya@example.com", "Your order shipped");
```

It doesn't know whether `Email` is a real SMTP call or a mock; it just calls `Send`. That's the same abstraction win as Strategy — and indeed, the two patterns overlap heavily. The **distinction** is intent:

- **Strategy** = "I have the consumer; let me change its algorithm."
- **Factory** = "I need an instance of the right type; give me one."

In production code with DI, the explicit factory often disappears because DI does the same job:

```csharp
// Registration (Program.cs)
services.AddKeyedTransient<INotificationService, EmailNotificationService>(NotificationKind.Email);
services.AddKeyedTransient<INotificationService, SmsNotificationService>(NotificationKind.Sms);

// Usage
public class OrderHandler
{
    public OrderHandler([FromKeyedServices(NotificationKind.Email)] INotificationService email) { ... }
}
```

That's why the kata also shows `RegistryNotificationFactory` — a dictionary-backed factory that mirrors how DI keyed services work internally.

### Strategy + Factory together

Real systems often combine the two. The factory creates the right strategy:

```csharp
IDiscountStrategy GetForCustomer(Customer c)
{
    if (c.IsPremium) return new PercentDiscount(15m);
    if (c.OrderCount > 50) return new FlatDiscount(200m);
    return new NoDiscount();
}

var calc = new PriceCalculator(GetForCustomer(customer));
```

The factory absorbs the "which strategy" decision; the calculator just runs whatever it's given. Each piece has one responsibility.

## Tradeoffs

- **Both patterns add classes.** Worth it when the alternative is sprawling conditionals; not worth it for two-branch, three-line decisions.
- **Strategy moves config into the strategy object.** A `FlatDiscount(amount)` carries its own `amount`; the calculator is dumb. That's a big readability win for non-trivial logic.
- **Factory is the gateway between "what kind to make" and "how to make it"** — change the construction logic in one place.
- **DI containers replace most factories.** If you're already using `IServiceProvider`, ask whether `services.AddTransient` does what you want before writing a factory class.
- **Don't over-engineer.** If a junior interviewer asks "what's a factory?", they want a one-method static class — not an Abstract Factory + DI container with reflection-based registration.

## Alternatives

1. **Function-as-strategy.** Instead of an `IDiscountStrategy` interface, accept `Func<decimal, decimal>`. Same flexibility, less boilerplate. Lose the ability to attach state cleanly.
2. **Pattern matching** (C# 8+ switch expression). For pure functions of input, replace strategy classes with a single switch expression. Composable; no class-explosion.
3. **Visitor pattern** — for double-dispatch where the algorithm depends on *both* the strategy and the input type. Heavy; rarely needed.
4. **Service locator** — anti-pattern in modern .NET. Avoid; use DI instead.

## Follow-up Questions

- Convert the `IDiscountStrategy` interface to a delegate `Func<decimal, decimal>`. What do you lose?
- Add a `Festival50Discount` that's only valid in October. Where does the date check go?
- The team adds 30 notification kinds. Does the switch in `NotificationFactory.Create` still scale? What's the alternative?
- How do you unit-test code that uses `NotificationFactory.Create` directly without DI? (Hint: it's hard — wrap it in an interface.)
- Why is `IServiceCollection.AddKeyedTransient` (in .NET 8+) a built-in factory pattern?

## Common Mistakes

- Using Strategy when a one-line `Math.Max` would do — over-engineering.
- Putting strategy *selection* logic inside the strategy itself — the calculator should not contain "which strategy to use" code; that goes in the factory or DI registration.
- Calling `NotificationFactory.Create(...)` from inside a class instead of injecting `INotificationService` directly — you've reinvented the service locator anti-pattern.
- Forgetting to throw on the default switch arm — silent fallback to the wrong service kind.
- Statically holding strategy instances as fields when they have per-call state — concurrency bugs.
