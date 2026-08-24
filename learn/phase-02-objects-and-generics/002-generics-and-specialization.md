---
id: "phase-02/002-generics-and-specialization"
title: "Why List<int> and List<string> Are Not the Same Code"
phase: 2
sequence: 2
difficulty: "advanced"
tags: ["generics", "jit", "constraints"]
prerequisites: ["phase-02/001-virtual-and-interface-dispatch"]
estimated_minutes: 13
---

## Concept

.NET generics are **reified**: the type argument survives compilation and is available at
runtime. That is the difference from Java's erasure, and it is why `typeof(List<int>)` is a
real, distinct type.

The JIT then makes a decision per instantiation:

- **Value type argument → its own compiled code.** `List<int>` and `List<double>` get
  separate machine code, with the element type's size and layout baked in. No boxing, and
  the JIT can inline comparisons and arithmetic.
- **Reference type argument → shared code.** `List<string>`, `List<Uri>`, and every other
  `List<SomeClass>` share *one* compilation, because every reference is the same size and
  shape. Type-specific information is passed at runtime through a hidden generic dictionary.

This is why generic collections eliminated the boxing that plagued `ArrayList`, and why a
program using `List<T>` over twenty struct types has twenty copies of that code.

## Key Insight

> One instantiation per value type; one shared instantiation for all reference types. The
> first is why generics are fast; the second is why they do not explode your binary.

:::visual generic-specialization

## Experiment

```csharp
Console.WriteLine(typeof(List<int>) == typeof(List<string>));
Console.WriteLine(typeof(List<>).MakeGenericType(typeof(int)) == typeof(List<int>));

// A static field lives once PER CLOSED TYPE, not once per generic definition.
Counter<int>.Count++;
Counter<int>.Count++;
Counter<string>.Count++;
Console.WriteLine($"int: {Counter<int>.Count}   string: {Counter<string>.Count}");

// Two equal strings that are NOT the same object.
var a = "ka" + "ta";                              // folded at compile time, interned
var b = new string("kata".ToCharArray());         // a distinct instance
Console.WriteLine(NaiveEquals(a, b));             // reference identity
Console.WriteLine(ProperEquals(a, b));            // EqualityComparer<string>.Default

static bool NaiveEquals<T>(T a, T b) where T : class? => ReferenceEquals(a, b);
static bool ProperEquals<T>(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);

class Counter<T> { public static int Count; }
```

## Expected Output

```
False
True
int: 2   string: 1
False
True
```

`NaiveEquals` compares references and says no; `ProperEquals` routes through
`EqualityComparer<string>.Default`, finds `string`'s `IEquatable<string>` implementation, and
says yes. Inside an unconstrained generic method you get the first behaviour by default —
which is almost never what you meant.

`Counter<int>` and `Counter<string>` have independent static fields — each closed generic
type is a distinct type with its own statics. This surprises people who use a static field
in a generic class as a process-wide cache.

## Challenge

1. Write `static T Sum<T>(T a, T b) where T : INumber<T> => a + b;` (needs .NET 7+) and call
   it with `int`, `double`, and `decimal`. Generic math is built on static abstract
   interface members — explain why that requires reified generics.
2. Benchmark summing a `List<int>` via `foreach` versus via `IEnumerable<int>`. The second
   is slower for two separate reasons — name both.
3. Add a `where T : struct` constraint to a method and try to pass `string`. Then remove the
   constraint and use `default(T)` — what changes about what the JIT can assume?

## Deep Dive

The `foreach` difference in challenge 2 is worth spelling out. `List<T>` exposes a **struct**
enumerator, and `foreach` binds to it by pattern-matching rather than through
`IEnumerable<T>`. So iterating a `List<int>` directly allocates nothing and the JIT can
inline `MoveNext`. Assign the same list to an `IEnumerable<int>` and `foreach` must go
through the interface: the struct enumerator gets **boxed** (one allocation), and every
`MoveNext`/`Current` becomes an interface call the JIT will not inline.

`EqualityComparer<T>.Default` deserves the same attention. On first use it inspects `T` and
picks a specialised comparer — `IEquatable<T>` if implemented, an enum-specific one,
a `Nullable<T>` one — and caches it in a static field of the closed generic type. Because
value-type instantiations get their own code, the JIT can often see through the whole thing
and devirtualise the comparison to a direct `int` compare.

## Common Mistakes

- **A static field in a generic type used as a global.** It is per closed type; `Cache<int>`
  and `Cache<string>` are different caches.
- **`typeof(T) == typeof(int)` inside shared reference-type code.** It works, but it means
  you wanted an overload or a constraint.
- **Declaring parameters as `IEnumerable<T>` in hot paths.** You lose the struct enumerator
  and inlining. Take `List<T>` or `Span<T>` where it matters.
- **Assuming a generic constraint is a runtime check.** Constraints are enforced by the
  compiler and by type loading, not by a guard at the top of your method.
