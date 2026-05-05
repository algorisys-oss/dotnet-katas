---
id: core/015-class-vs-struct
title: "Class vs struct — where they live in memory, how assignment works, when to use each"
topic: core
subtopic: types
difficulty: junior
companies: []
tags: [class, struct, value-type, reference-type, memory]
estimated_minutes: 15
---

## Problem

A common Beginner / Junior question:

> "What is the difference between a class and a struct in C#? When would you use each?"

Show the difference in two areas where it matters most: **assignment semantics** and **memory location**. Then give one production rule for picking between them.

## Clarifying Questions

- Do you want me to also cover `record class` and `record struct`? (Briefly — they don't change the value/reference semantics.)
- Are nested structs in concern? (Yes — they live inline in the parent.)
- What about `readonly struct`? (Worth mentioning for performance.)

## Solution

```csharp
public class PointClass    { public int X { get; set; } public int Y { get; set; } }
public struct PointStruct  { public int X; public int Y; public PointStruct(int x, int y) { X = x; Y = y; } }

// Assignment semantics differ:
var a = new PointClass  { X = 1, Y = 2 };  var b = a;  b.X = 99;  // a.X is now 99
var p = new PointStruct(1, 2);              var q = p;  q.X = 99;  // p.X is still 1
```

## Walkthrough

### What "value type" vs "reference type" actually means

A **class** is a *reference type*. The variable stores a *pointer* to an object on the **heap**. Assigning one variable to another copies the pointer — both now refer to the same object.

A **struct** is a *value type*. The variable holds the *bytes* of the value directly. The location depends on where the variable is declared:

- **Local variable in a method** → on the stack.
- **Field in a class** → inline inside the parent object on the heap.
- **Field in a struct** → inline inside the parent struct.
- **In a `List<T>` or array** → inline in the array's contiguous backing storage.

Assignment of a struct copies the bytes. Two struct variables are independent.

```text
Class:                        Struct:
                               
    a ───┐                     a:  [X=1, Y=2]
         ├──→  [X=1, Y=2]      
    b ───┘     (one heap obj)  b:  [X=1, Y=2]   ← separate copy

  b.X = 99 changes the         b.X = 99 changes
  one shared object            only b's copy
```

### Method calls — pass-by-value default

C# is pass-by-value by default. For a class, "the value" is the pointer — so the method sees the same object. For a struct, the bytes are copied — the method gets its own local copy. Use `ref` (or `in` for read-only) to share the struct without copying.

```csharp
// Passing a struct copies the bytes. Caller's struct is unchanged.
void M(PointStruct p) { p.X = 999; }

// Passing a class copies the pointer. Method sees the same object.
void M(PointClass p)  { p.X = 999; }    // caller's object now has X = 999

// Pass struct by ref to mutate the caller's value.
void M(ref PointStruct p) { p.X = 999; }
```

### `default` differs

```csharp
PointClass? c = default;     // null
PointStruct s = default;     // zero-initialised: X = 0, Y = 0 (NOT null)
```

Structs cannot be null (unless you make a `Nullable<T>` / `T?`). They always have *some* value, even if you didn't initialise. This is occasionally what makes structs convenient — coordinates, time spans, monetary amounts that always make sense at zero.

### Default equality is different too

Classes compare by reference (same object). Structs compare *all field values* — built-in via reflection, slow but correct out of the box. For performance, override `Equals` and `GetHashCode` on structs you compare often (see core/016).

```csharp
new PointClass{X=1,Y=2}.Equals(new PointClass{X=1,Y=2})    // false (different refs)
new PointStruct(1,2).Equals(new PointStruct(1,2))          // true  (same values)
```

### When to use a struct — the rules

The official .NET guidelines say use a struct when **all** of:

- It logically represents a **single value** (a point, a money amount, a time span, a colour).
- Its size is **≤ 16 bytes** (≈ four ints).
- It is **immutable** (or you can make it readonly).
- It is **not boxed often** (each box copies onto the heap, defeating the purpose).

Examples in the BCL: `int`, `decimal`, `DateTime`, `TimeSpan`, `Guid`, `Vector3`, `KeyValuePair<TKey, TValue>`. All of those satisfy the four criteria.

For everything else — domain entities, services, data transfer objects with many fields, types that escape into collections frequently — use a class.

### `readonly struct` — the modern best practice

```csharp
public readonly struct ReadonlyPoint
{
    public int X { get; }
    public int Y { get; }
    public ReadonlyPoint(int x, int y) { X = x; Y = y; }
}
```

A `readonly struct` cannot have mutable fields or auto-properties. Two wins:

1. **Cannot mutate accidentally** — fewer bugs from "I copied this struct and changed it expecting the original to update".
2. **No defensive copies.** When you call a method on a `readonly struct` field, the compiler doesn't copy first. For non-readonly structs the compiler makes a defensive copy on every method call to a field — surprisingly expensive in tight loops.

If you're writing a struct in 2025, default to `readonly struct` unless you need mutation.

### When the "stack vs heap" line gets blurry

The "structs go on the stack" rule is a simplification. A struct that's a *field of a class* lives on the heap, inside that parent object. A struct stored in a `List<T>` lives in the heap-allocated array. A struct *captured by a lambda* gets boxed onto the heap. So treat "stack vs heap" as "where the bytes live", not as a fundamental property of the type.

## Tradeoffs

- **Structs avoid heap allocation** for short-lived values — reduces GC pressure. Critical in hot loops, graphics, parsers.
- **Class assignment is one pointer copy (8 bytes on 64-bit).** Struct assignment copies *all* fields. For a 64-byte struct, that's much more expensive than one pointer.
- **Boxing kills struct perf.** `object o = myStruct;` allocates on the heap and copies. Avoid in hot paths.
- **Mutable structs are confusing.** `someList[0].X = 5;` doesn't work as expected (modifies a copy, not the list element). Prefer `readonly struct`.
- **Generics with constraints** (`where T : struct`) avoid boxing entirely; common pattern for high-perf libraries.

## Alternatives

1. **`record class`** (C# 9+) — reference type with built-in value equality and `with` expressions. Best for immutable DTOs.
2. **`record struct`** (C# 10+) — value type with same value-equality benefits. Use for immutable coordinates / amounts.
3. **`ref struct`** (C# 7.2+) — stack-only struct (`Span<T>`, `ReadOnlySpan<T>`). Cannot escape to the heap. For zero-alloc parsing / pipes.
4. **Tuples** (`(int X, int Y)`) — built-in lightweight struct with structural equality. Good for short-lived "two-value" returns; not for domain types.

## Follow-up Questions

- Why does `List<PointStruct>` need to be careful when modifying elements? (`list[i].X = 5` doesn't work — the indexer returns a copy. Use `list[i] = list[i] with { X = 5 }` for record structs.)
- What is *boxing*, and how does it affect a struct's performance characteristics?
- Why can't a struct have a parameterless constructor before C# 10? (And what changed in C# 10?)
- Where do struct fields *of a class* live in memory?
- What's the difference between `in` and `ref` parameter modifiers for structs?

## Common Mistakes

- Making a large struct (32+ fields) — every assignment, parameter pass, and array slot copy is now expensive.
- Mutable structs in `List<T>` / `Dictionary<TKey, TValue>` — the indexer returns a copy, mutations vanish.
- Not making a struct `readonly` — every method call on a struct field generates a defensive copy.
- Boxing in hot paths — passing a struct to anything typed as `object` allocates.
- Using a class for tiny, immutable, frequently-allocated values (Money, TimeRange) — wastes GC pressure.
