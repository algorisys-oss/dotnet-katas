---
id: core/013-oop-fundamentals
title: "Explain the four pillars of OOP with code — and when to pick interface over abstract class"
topic: core
subtopic: oop
difficulty: junior
companies: []
tags: [oop, encapsulation, inheritance, polymorphism, abstraction]
estimated_minutes: 20
---

## Problem

Common Beginner / Fresher interview questions:

1. **Explain the four pillars of OOP with real-world examples.**
2. **Difference between abstract class and interface — when to use each?**
3. **What does `virtual` do, and how is it different from `abstract`?**

Show all four pillars in code. Use real domain examples (bank account, payroll, payments). At the end, write one sentence per pillar that you could say out loud in an interview.

## Clarifying Questions

- Should examples be simple or close to production code? (Simple — interviewer wants to see the concept clearly.)
- Do you want me to use modern C# features (records, init properties)? (Yes if natural, but keep it readable.)
- Are examples expected to compile, or just illustrate? (Compile — that's what `Solution/` is for.)

## Solution

The four pillars in one C# file:

```csharp
// 1. ENCAPSULATION — keep state private; expose only validated operations.
public class BankAccount
{
    private decimal _balance;                       // private — outside code can't touch directly
    public decimal Balance => _balance;             // read-only view
    public void Deposit(decimal amount) { ... }     // validated method
    public bool TryWithdraw(decimal amount) { ... } // validated method
}

// 2. INHERITANCE — share base state and behaviour.
public abstract class Employee
{
    public string Name { get; }
    public decimal BaseSalary { get; }
    public abstract decimal CalculateMonthlyPay();  // each child MUST implement
    public virtual string Designation() => "Employee";  // child MAY override
}

public class FullTimeEmployee : Employee { ... }
public class Contractor : Employee { ... }

// 3. POLYMORPHISM — same call, right behaviour for the actual type.
public static decimal TotalPay(IEnumerable<Employee> staff) =>
    staff.Sum(e => e.CalculateMonthlyPay());
//          ↑ runtime picks FullTime's or Contractor's version

// 4. ABSTRACTION — capability without forcing inheritance hierarchy.
public interface IPaymentMethod
{
    bool Charge(decimal amount);
}

public class UpiPayment : IPaymentMethod { ... }
public class CardPayment : IPaymentMethod { ... }
// Order.Pay accepts ANY IPaymentMethod — UPI, Card, future wallet, future EMI...
```

## Walkthrough

### 1. Encapsulation — "hide the inside, expose the operations"

The `_balance` field is private. No outside code can write `account._balance = -500`. The only way to change it is through `Deposit` or `TryWithdraw`, both of which validate inputs. This is the core "data is safe" property — invariants stay enforced because all changes go through one place.

In Beginner interviews, the typical example is: "Imagine `Balance` was public. What's the bug?" Answer: anyone could write `account.Balance -= 1_00_000;` and skip the overdraft check. Encapsulation prevents that by design.

### 2. Inheritance — "share the common parts"

`Employee` holds the parts every employee has: `Name`, `BaseSalary`. `FullTimeEmployee` and `Contractor` reuse those without re-declaring. Then each adds its own pay calculation.

The `abstract` keyword on `CalculateMonthlyPay` says: **every** subclass must implement this. The class is incomplete — you cannot create `new Employee(...)`. The compiler will reject it.

The `virtual` keyword on `Designation` says: subclasses **may** override this; if they don't, the base implementation runs. So `virtual` is "optional override", `abstract` is "required override".

```csharp
abstract  → child MUST override (and the parent class can't be instantiated)
virtual   → child MAY override (parent has a working default)
```

### 3. Polymorphism — "one call site, many behaviours"

```csharp
public static decimal TotalPay(IEnumerable<Employee> staff) =>
    staff.Sum(e => e.CalculateMonthlyPay());
```

`TotalPay` doesn't know whether `e` is a `FullTimeEmployee` or `Contractor`. The CLR looks at the actual object at runtime and dispatches to the correct override. This is what lets you mix types in one collection and treat them uniformly — the foundation of clean code.

Without polymorphism you'd write `if (e is FullTimeEmployee ft) ... else if (e is Contractor c) ...` everywhere. That's exactly what OOP exists to avoid.

### 4. Abstraction — "what it does, not how"

`IPaymentMethod` defines a *capability* — "this thing can charge an amount". `UpiPayment` and `CardPayment` are *unrelated types*; they don't share a base class. But both can `Charge`, so both implement the interface.

`Order.Pay(total, method)` accepts any `IPaymentMethod`. Tomorrow when the team adds `WalletPayment` and `EmiPayment`, the `Order` class doesn't change — just create the new class implementing the interface.

### Abstract class vs interface — the picking rule

| Question | Abstract class | Interface |
|---|---|---|
| Can have state (fields)? | Yes | No (until C# 8 default impls) |
| Can a class have multiple? | No (single inheritance) | Yes (multiple) |
| Constructor? | Yes | No |
| Default method body? | Yes | Yes since C# 8 (rare in practice) |
| Use when... | types are clearly *related* (employees, vehicles) | types are *unrelated* but share a capability (anything that can `Save`, `Print`, `Charge`) |

Quick mental rule: **"is-a" → abstract class. "can-do" → interface.**

- `FullTimeEmployee` *is an* `Employee` → inheritance.
- `UpiPayment` *can do* charging → interface.

In .NET, most modern code prefers interfaces because they compose better with dependency injection. Abstract classes still win when there's genuine shared state and behaviour to factor out.

### `virtual` vs `abstract` in one line

- `abstract`: "I have no implementation. Subclass *must* provide one."
- `virtual`: "I have an implementation. Subclass *may* replace it with `override`."

If you write a method without either keyword, subclasses cannot replace it — they can only *hide* it with `new`, which is a different and rarely-correct pattern.

## Tradeoffs

- **Encapsulation costs nothing** in C# — `private` is the default; just stick to it.
- **Inheritance hierarchies more than 2-3 levels deep tend to hurt.** Prefer composition (holding objects) over deep inheritance trees.
- **Interfaces over abstract classes for new code** — easier to mock for tests, easier to add second implementations.
- **Don't over-engineer.** A simple `class Order { ... }` with no inheritance and no interface is fine for code with one consumer.

## Alternatives

1. **Composition over inheritance.** Instead of `Contractor : Employee`, hold an `EmployeeData` object inside `Contractor`. More flexible but more typing.
2. **Records (C# 9+).** For pure data with built-in equality, `public record Employee(string Name, decimal BaseSalary)` replaces the boilerplate.
3. **Default interface methods (C# 8+).** Interfaces can have implementations now. Useful for adding methods without breaking implementers; rarely needed in app code.
4. **Sealed classes.** Mark a class `sealed` to forbid further inheritance. Sensible default for concrete leaf classes.

## Follow-up Questions

- Why is the `BankAccount.Owner` property exposed but the balance is not directly settable?
- What does `protected` mean — and why does the `Employee` constructor use it?
- What happens if I write `new Employee("X", 50000)` directly? (Compile error — abstract class.)
- Can a struct inherit from a class? (No — structs only implement interfaces.)
- Why does `IEnumerable<Employee>` accept a `List<FullTimeEmployee>`? (Covariance — separate topic.)

## Common Mistakes

- Making fields `public` for "convenience" — encapsulation gone, invariants broken.
- Using inheritance to share code that doesn't represent an *is-a* relationship — leads to fragile hierarchies. Use composition instead.
- Marking everything `virtual` "just in case" — opens up override paths you don't intend; constrains refactoring.
- Confusing interface and abstract class — picking one without thinking about the *is-a* vs *can-do* distinction.
- Putting domain logic on the *consumer* (in `if/else` chains by type) instead of the type itself. Polymorphism exists exactly to remove those chains.
