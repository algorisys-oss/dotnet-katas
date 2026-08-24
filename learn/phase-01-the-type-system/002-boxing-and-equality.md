---
id: "phase-01/002-boxing-and-equality"
title: "Boxing, and Why Two Equal Things Can Be Unequal"
phase: 1
sequence: 2
difficulty: "intermediate"
tags: ["boxing", "equality", "gethashcode", "allocations"]
prerequisites: ["phase-01/001-value-and-reference-types"]
estimated_minutes: 14
---

## Concept

**Boxing** wraps a value type in a freshly allocated heap object so it can be treated as
`object` or as an interface. It is a copy plus an allocation, and it happens silently:
assigning to `object`, adding to a non-generic collection, passing to a `params object[]`,
or calling an interface method on a struct through an unconstrained generic.

**Equality** in C# has four separate mechanisms that do not have to agree:

| Mechanism | Dispatch | Default for a class | Default for a struct |
|---|---|---|---|
| `==` | compile-time, non-virtual | reference identity | does not compile |
| `Equals(object)` | virtual | reference identity | field-by-field, via reflection |
| `IEquatable<T>.Equals(T)` | interface, no boxing | not implemented | not implemented |
| `GetHashCode()` | virtual | identity-derived | field-derived |

Dictionaries and sets use `Equals` + `GetHashCode`. `==` is chosen by the compiler from the
*static* type, which is how the same two objects compare one way as `string` and another as
`object`.

## Key Insight

> `==` is resolved at compile time from the declared type; `Equals` is resolved at runtime
> from the actual type. When they disagree, `==` is the one that surprises you.

## Experiment

```csharp
object a = "kata";
object b = new string("kata".ToCharArray());   // same characters, different object

Console.WriteLine($"(object)a == (object)b   : {a == b}");
Console.WriteLine($"a.Equals(b)              : {a.Equals(b)}");
Console.WriteLine($"(string)a == (string)b   : {(string)a == (string)b}");

int x = 42;
object boxed1 = x;
object boxed2 = x;                              // a SECOND box — another allocation
Console.WriteLine($"boxed1 == boxed2         : {boxed1 == boxed2}");
Console.WriteLine($"boxed1.Equals(boxed2)    : {boxed1.Equals(boxed2)}");

// Mutating the original never shows through the box: the box holds a copy.
x = 99;
Console.WriteLine($"boxed1 still             : {boxed1}");

// A struct without IEquatable falls back to reflection-based comparison.
var before = GC.GetAllocatedBytesForCurrentThread();
var set = new HashSet<DateTime>();
for (var i = 0; i < 100_000; i++) set.Add(new DateTime(2020, 1, 1).AddSeconds(i));
Console.WriteLine($"allocated: {GC.GetAllocatedBytesForCurrentThread() - before:N0} bytes");
```

## Expected Output

```
(object)a == (object)b   : False
a.Equals(b)              : True
(string)a == (string)b   : True
boxed1 == boxed2         : False
boxed1.Equals(boxed2)    : True
boxed1 still             : 42
allocated: 6,037,624 bytes
```

Line 1 is reference comparison, because at that point the static type is `object` and
`object`'s `==` is identity. Line 3 is `string.operator ==`, chosen because the static type
is now `string`. Same two objects, opposite answers. The two boxes of `42` are two distinct
heap objects, so `==` is false while `Equals` is true.

## Challenge

1. Write `struct Money { decimal Amount; string Currency; }` with no `Equals` override, put
   200,000 of them in a `HashSet<Money>`, and measure allocations. Now implement
   `IEquatable<Money>` and `GetHashCode` and measure again. Explain the difference.
2. Make a class where `Equals` returns true for two instances but `GetHashCode` returns
   different values. Put one in a `Dictionary` and look the other up. What happens, and why
   is it not an exception?
3. Convert `Money` to a `record struct`. Which of the four mechanisms does the compiler
   generate for you?

## Deep Dive

The default `ValueType.Equals` is the hidden cost in that experiment. If a struct contains
any reference-type field or any field that is not bit-comparable, the runtime falls back to
**reflection over the fields** — slow, and it boxes each field along the way. Implementing
`IEquatable<T>` gives the generic collections a strongly-typed, non-virtual, non-boxing
path: `EqualityComparer<T>.Default` detects the interface and picks a specialised comparer.

The `GetHashCode` contract is one-directional and absolute: **equal objects must have equal
hash codes**; unequal objects may collide. Breaking it does not throw — it makes your key
unfindable in a dictionary, sometimes, depending on bucket layout. Use
`HashCode.Combine(a, b, c)` rather than hand-rolled XOR arithmetic.

`record` and `record struct` generate all of it — `Equals`, `IEquatable<T>`,
`GetHashCode`, `==`, and `!=` — from the members, which is the strongest argument for using
them for value-like data.

## Common Mistakes

- **Overriding `Equals` and forgetting `GetHashCode`.** The compiler warns; heed it.
- **Using `==` on a generic `T`.** Inside `void M<T>(T a, T b)`, `a == b` either fails to
  compile or resolves to reference equality. Use `EqualityComparer<T>.Default.Equals(a, b)`.
- **`if (myEnum.HasFlag(Flags.X))` in a hot loop.** `HasFlag` boxes both operands. Use
  `(myEnum & Flags.X) != 0`.
- **Treating boxing as free because it is invisible.** In a tight loop it is the difference
  between zero allocations and gigabytes of gen 0 traffic.
