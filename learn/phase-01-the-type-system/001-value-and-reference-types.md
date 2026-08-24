---
id: "phase-01/001-value-and-reference-types"
title: "Value Types, Reference Types, and Who Owns the Copy"
phase: 1
sequence: 1
difficulty: "beginner"
tags: ["types", "memory", "struct", "class"]
prerequisites: ["phase-00/001-from-csharp-to-machine-code"]
estimated_minutes: 12
---

## Concept

Every C# type is either a **value type** (`struct`, `enum`, and all the primitives) or a
**reference type** (`class`, `interface`, `delegate`, array, `string`).

The difference is what a variable of that type *holds*:

- A value-type variable holds **the value itself**. Assigning copies the bytes.
- A reference-type variable holds **a reference** to an object elsewhere. Assigning copies
  the reference; both names now point at one object.

The common shorthand "structs go on the stack, classes go on the heap" is a useful first
approximation and wrong in the details. A `struct` field inside a `class` lives on the heap
with its owner. A captured local lives in a compiler-generated heap object. What never
changes is the *copy semantics*, and that is what actually causes bugs.

## Key Insight

> Copy semantics follow the type, not the storage location. `struct` means "assigning
> duplicates it"; `class` means "assigning aliases it".

:::visual stack-heap

## Experiment

```csharp
var s1 = new PointS { X = 1, Y = 2 };
var s2 = s1;
s2.X = 99;

var c1 = new PointC { X = 1, Y = 2 };
var c2 = c1;
c2.X = 99;

Console.WriteLine($"struct: s1.X={s1.X}  s2.X={s2.X}");
Console.WriteLine($"class:  c1.X={c1.X}  c2.X={c2.X}");
Console.WriteLine($"same object? struct={ReferenceEquals(null, null)} class={ReferenceEquals(c1, c2)}");

// The trap: a struct in a collection is returned BY VALUE.
var list = new List<PointS> { new() { X = 1 } };
// list[0].X = 42;                 // compile error — you'd be mutating a temporary copy
var copy = list[0];
copy.X = 42;
Console.WriteLine($"list[0].X = {list[0].X}");

var arr = new PointS[] { new() { X = 1 } };
arr[0].X = 42;                     // arrays are special: this mutates in place
Console.WriteLine($"arr[0].X  = {arr[0].X}");

struct PointS { public int X, Y; }
class  PointC { public int X, Y; }
```

## Expected Output

```
struct: s1.X=1  s2.X=99
class:  c1.X=99  c2.X=99
same object? struct=True class=True
list[0].X = 1
arr[0].X  = 42
```

`s1` is untouched because `s2` is a separate value. `c1` changed because `c1` and `c2` name
the same heap object. `list[0]` returns a copy, so mutating it is lost — while `arr[0]`
returns a *reference* to the element, so the mutation sticks. That asymmetry between
`List<T>` and `T[]` is a real and frequently-hit trap.

## Challenge

1. Add `readonly` to the struct declaration (`readonly struct PointS`) and make the fields
   `readonly`, initialising via a constructor. Which lines stop compiling, and why is that
   an improvement?
2. Write a method `void Move(PointS p)` that sets `p.X = 7`, and a second `void Move(ref PointS p)`.
   Call both and print the result. Explain the difference in one sentence.
3. Put a `PointS` field inside a `PointC` and allocate the class. Where does the struct's
   memory live? Does that change its copy semantics?

## Deep Dive

The `List<T>` indexer returns `T`, so for a struct you get a copy — and C# refuses to let
you assign to a field of that copy because the change would be silently discarded. The
array indexer is compiled to an address computation, so `arr[0].X = 42` writes through to
the element. `CollectionsMarshal.AsSpan(list)` gives you the array-like behaviour for a
`List<T>` when you genuinely need it.

The same "invisible copy" problem is why **mutable structs are discouraged**. A `readonly
struct` sidesteps it by making mutation impossible, and it also lets the compiler stop
emitting defensive copies when the struct is accessed through a `readonly` field or an
`in` parameter — so `readonly struct` is usually both safer *and* faster.

Structs are worth reaching for when the type is small (roughly ≤ 16 bytes), immutable,
short-lived, and allocated in bulk — points, IDs, keys. Above that size, passing by value
starts to cost more than the allocation you avoided.

## Common Mistakes

- **Mutable structs.** Every access through a property, an `in` parameter, or a collection
  may hand you a copy. Make structs `readonly`.
- **Expecting `list[i].Field = x` to work like an array.** It does not compile for structs,
  and if you route around it with a local, the change is lost.
- **Reaching for `struct` for performance without measuring.** A 64-byte struct passed
  through five call frames is copied five times.
