---
id: core/016-equality-semantics
title: "== vs .Equals() in C# — and how to override them safely (with GetHashCode contract)"
topic: core
subtopic: types
difficulty: junior
companies: []
tags: [equality, equals, gethashcode, operator-overload, record]
estimated_minutes: 20
---

## Problem

Common Beginner question:

> "What is the difference between `==` and `.Equals()` in C#?"

Build four classes that demonstrate the difference:

1. Default `class` — both `==` and `Equals` compare references.
2. `class` with custom equality (Customer-by-id).
3. `record` — value equality for free.
4. `struct` — built-in value equality.

Show how to override `==`, `Equals`, and `GetHashCode` together, and why the `HashSet<T>` contract requires all three.

## Clarifying Questions

- "Equality on what basis?" — sometimes business key (id), sometimes structural (all fields). Different domains, different choices.
- Are we writing the type, or consuming a third-party type? You can override on yours; not on theirs.
- Are records acceptable? If yes, most "value equality on a class" use cases collapse to `record`.

## Solution

```csharp
// 1. Default class — reference equality.
public class CustomerDefault { public int Id { get; set; } public string Email { get; set; } }

// 2. Custom equality on a class — equal when Ids match (regardless of Email).
public class CustomerById : IEquatable<CustomerById>
{
    public int Id { get; set; }
    public string Email { get; set; } = "";

    public bool Equals(CustomerById? other) => other is not null && Id == other.Id;
    public override bool Equals(object? obj) => obj is CustomerById c && Equals(c);
    public override int GetHashCode() => Id.GetHashCode();
    public static bool operator ==(CustomerById? a, CustomerById? b) =>
        ReferenceEquals(a, b) || (a is not null && a.Equals(b));
    public static bool operator !=(CustomerById? a, CustomerById? b) => !(a == b);
}

// 3. Record — value equality automatically.
public record CustomerRecord(int Id, string Email);

// 4. Struct — built-in value equality via reflection (slow but correct).
public struct PointStruct { public int X; public int Y; ... }
```

## Walkthrough

### Default class — reference equality

```csharp
var a = new CustomerDefault { Id = 1, Email = "x@y.com" };
var b = new CustomerDefault { Id = 1, Email = "x@y.com" };

a == b        // false — different heap objects
a.Equals(b)   // false — Object.Equals default = ReferenceEquals
```

`==` for reference types is `ReferenceEquals` by default. `.Equals` inherits the same behaviour from `Object.Equals(object)` unless you override it. So two "logically identical" customers are not equal — they're different objects in memory.

### Custom equality — override `Equals`, `GetHashCode`, and `==`/`!=` together

The contract has four parts. Get any one wrong and `HashSet<T>` / `Dictionary<TKey, T>` will misbehave.

**1. `Equals(object?)` and `Equals(T?)`.** Always override `Equals(object?)` from `Object`. Implement `IEquatable<T>` for the typed version — avoids boxing when called by generic collections.

**2. `GetHashCode`.** *Must* satisfy: equal objects → equal hash codes. Reverse is not required (different objects can collide). The hash should be derived from the same fields used in `Equals`.

```text
THE CONTRACT:
  a.Equals(b) == true   ⇒   a.GetHashCode() == b.GetHashCode()
```

If you violate this, hash-based containers will skip your entry. Inserts pass; lookups fail; the bug is invisible until you're in production wondering why one user sees their cart and another doesn't.

**3. `==` / `!=` operators.** Should match `Equals`. Otherwise readers see `a == b` is false but `a.Equals(b)` is true — a debugging nightmare.

**4. Null-safety.** `==` is called even when one side is `null`. The override must handle `null` without throwing.

```csharp
public static bool operator ==(CustomerById? a, CustomerById? b) =>
    ReferenceEquals(a, b)            // both null OR same ref → true
    || (a is not null && a.Equals(b));   // a non-null and matches b
```

The kata's `Custom_equality_handles_null_safely` test proves this: `null == null` is true, `null == customer` is false, both directions work.

### Records — value equality without the boilerplate

```csharp
public record CustomerRecord(int Id, string Email);

new CustomerRecord(1, "x") == new CustomerRecord(1, "x")   // true — every property compared
```

The compiler synthesises `Equals`, `GetHashCode`, and `==` based on every property. You get equality for free at the cost of "all properties matter" semantics — which is what you want for value-shaped types (DTOs, money amounts, addresses).

If you want some properties excluded from equality, you can't easily get there with records — you'd be back to writing it by hand. Most domain entities (with an `Id`) end up needing the manual override pattern above.

### Structs — value equality by default, but slow

The default `Equals` for a struct uses reflection to compare every field. Correct, but allocates per call (boxes the field values) and is ~100× slower than a hand-written override. For structs you compare often (in collections, in tight loops), always override `Equals` and `GetHashCode` explicitly.

```csharp
public struct PointStruct : IEquatable<PointStruct>
{
    public int X, Y;
    public bool Equals(PointStruct other) => X == other.X && Y == other.Y;
    public override bool Equals(object? obj) => obj is PointStruct p && Equals(p);
    public override int GetHashCode() => HashCode.Combine(X, Y);
}
```

`HashCode.Combine` (.NET Core 2.1+) is the canonical way to mix multiple field hashes safely.

### When does this matter in interview answers

- **`HashSet<T>` / `Dictionary<TKey,T>` for custom types** — must override the contract.
- **EF Core change tracking** uses `Equals` to decide if a tracked entity matches a query result — wrong override leads to duplicate-tracking bugs.
- **Unit tests with `Assert.Equal(a, b)`** — uses `Equals`. If yours compares by reference, the test fails on logically equal objects.
- **`is` patterns and switch expressions** — pattern matching uses `Equals` for constant patterns.

### `string` is the special case

`string` is a reference type, but `==` is overloaded to compare *characters*. So `"hello" == "hello"` is true even though they may be different references (or the same — strings are interned). This is the only common reference type where `==` does what most developers expect.

```csharp
"hello" == "hello"             // true — string overrides ==
new StringBuilder("a").ToString() == "a"   // true — both produce equal strings
```

## Tradeoffs

- **Override the full contract or none of it.** Half-measures (override `Equals` but not `GetHashCode`) silently break collections.
- **Records collapse most equality boilerplate.** Use them for new value-shaped types.
- **Custom `Equals` on a class with mutable id is a footgun.** Mutating the id after the object is in a `HashSet` corrupts the set permanently. Make equality fields `init`-only.
- **`GetHashCode` should be cheap and well-distributed.** Slow hashes ruin `Dictionary<TKey,T>` performance; clustered hashes cause collisions.
- **Don't override `GetHashCode` to "always return 1".** Compiles, "works", but reduces every dictionary to a linked list.

## Alternatives

1. **`IEqualityComparer<T>`** — supply equality logic externally without modifying the type. Useful for third-party types or context-specific equality (case-insensitive, locale-aware).
2. **`record struct`** (C# 10+) — value type with built-in value equality, no boxing overhead.
3. **`StringComparer.OrdinalIgnoreCase`** for case-insensitive string comparison — don't roll your own with `.ToLower()`.

## Follow-up Questions

- Why does `HashSet<T>` need `GetHashCode`? Walk through what happens on `Add` and `Contains`.
- Override `Equals` but not `GetHashCode`. What goes wrong, and when?
- Why does `string` override `==` but most reference types don't?
- Compare two `decimal` values — `==` works as expected. Why? (`decimal` is a struct.)
- For an EF entity with an autoincrement `Id`, how do you handle equality before the entity is saved (Id = 0)?

## Common Mistakes

- Override `Equals` but not `GetHashCode` — compiler warns; ignoring the warning breaks `HashSet`/`Dictionary`.
- Override `Equals` but not `==` — `a == b` and `a.Equals(b)` give different answers; debugging hell.
- Including mutable fields in `GetHashCode` — mutating after insert corrupts hash containers.
- Returning `0` from `GetHashCode` to "make it work" — collapses dictionary lookups to O(n).
- Forgetting null-safety in `==` operator overload — first comparison with null throws.
- Using `==` to compare two `object` references when both contain strings — works for strings (special case) but breaks for any other type.
