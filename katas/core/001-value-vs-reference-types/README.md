---
id: core/001-value-vs-reference-types
title: "Why does modifying a struct field inside a List<T> silently fail?"
topic: core
subtopic: memory-model
difficulty: mid
companies: [Microsoft, Amazon, Flipkart]
tags: [struct, value-types, list, mutability, indexer]
estimated_minutes: 20
---

## Problem

A candidate writes this code and is surprised that `points[0].X` stays `0`:

```csharp
public struct Point { public int X; public int Y; }

var points = new List<Point> { new Point { X = 0, Y = 0 } };
points[0].X = 42;                  // compile error OR silent no-op?
Console.WriteLine(points[0].X);    // what prints?
```

Questions the interviewer asks:

1. Does this compile? If yes, what prints? If no, what's the error?
2. Replace `List<Point>` with `Point[]` — now what happens?
3. Change `struct Point` to `class Point` — now what happens?
4. Fix the `List<Point>` version so that `points[0].X == 42` after the assignment, without changing `Point` to a class.

## Clarifying Questions

- Are we on a recent C# (8+) version? (Answer matters because `ref` returns affect one of the fixes.)
- Is `Point` allowed to become a `record struct`, a `class`, or must it stay a mutable `struct`?
- Is there a correctness-vs-perf constraint? Structs are here for a reason — usually cache locality or GC pressure.

## Solution

Compile / run behaviour for the three variants:

```csharp
// 1. List<Point> — struct
var list = new List<Point> { new Point { X = 0, Y = 0 } };
list[0].X = 42;    // CS1612: Cannot modify the return value of 'List<Point>.this[int]' because it is not a variable

// 2. Point[] — struct
var arr = new[] { new Point { X = 0, Y = 0 } };
arr[0].X = 42;     // compiles AND works — arr[0].X is 42

// 3. List<Point> — class
var clist = new List<CPoint> { new CPoint { X = 0, Y = 0 } };
clist[0].X = 42;   // compiles AND works — clist[0].X is 42
```

Fix for the `List<Point>` struct case — read, mutate, write back:

```csharp
var p = list[0];
p.X = 42;
list[0] = p;
```

Or, in modern C#, use `CollectionsMarshal.AsSpan(list)` to get a `Span<Point>` whose indexer returns a `ref`:

```csharp
using System.Runtime.InteropServices;
var span = CollectionsMarshal.AsSpan(list);
span[0].X = 42;   // works — span indexer returns ref Point
```

## Walkthrough

Two runtime facts explain everything:

1. **A `struct` is copied when it's read through most APIs.** `List<T>`'s indexer getter is declared `public T this[int index] { get; set; }` — `get` returns `T` *by value*. For a struct, that means **a copy**. Mutating the copy mutates nothing observable.

2. **An array's indexer returns by reference.** `arr[0]` is an *lvalue* — it refers directly to the slot in the array buffer. The compiler emits `ldelema` (load element address) for struct arrays, so `arr[0].X = 42` writes into the buffer.

That's why C# rejects `list[0].X = 42` with **CS1612: Cannot modify the return value ... because it is not a variable**. The compiler *could* have silently let it compile and produced the no-op (which is exactly what early C# 1.0 allowed); it was tightened precisely because it was a pitfall.

IL sketch for the array case:

```text
ldloc.0              // load arr
ldc.i4.0             // load index 0
ldelema Point        // ldelema — load ELEMENT ADDRESS (a managed pointer)
ldc.i4.s 42
stfld int32 Point::X // store field through the pointer
```

For the `List<T>` case there is no `ldelema` — the indexer is a method call returning the value, so the result lives on the evaluation stack, not in the list.

Classes sidestep the whole thing: `clist[0]` returns a *reference* to the same heap object. Mutating through that reference mutates the original.

```text
Stack / heap for `List<Point>` (struct):

list.items  ->  [ Point{X=0,Y=0} | ... ]
list[0]  ------>  copy: (X=0,Y=0)   <-- you mutate this copy, not the buffer
                  ^-- CS1612 prevents you from even writing it

Stack / heap for `List<CPoint>` (class):

list.items  ->  [ ref --------------> CPoint { X=0, Y=0 }  (on heap)
list[0].X = 42   writes through the ref into the heap object
```

The `CollectionsMarshal.AsSpan(list)` trick works because `Span<T>`'s indexer returns `ref T`, not `T`. The span wraps the list's internal `T[] _items` buffer directly — same `ldelema`-style semantics as an array.

## Tradeoffs

- **Read / mutate / write-back** is the safest fix: works on every `List<T>`-like API, is obvious to readers, zero hidden tricks. Cost: one copy in, one copy out per mutation.
- **`CollectionsMarshal.AsSpan`** avoids the copies and reads/writes the buffer in place. Cost: the span is only valid until the next structural change (`Add`, `Remove`, `Clear`, or any capacity change); mutating the list while holding the span is undefined behaviour. Use only when the hot loop dominates profiling.
- **Change `struct` to `class`**: fixes the symptom but reintroduces per-element heap allocation and GC pressure. Usually the wrong move — the struct was there for a reason.
- **Change `struct` to `record struct`**: does not change the mutation semantics. Records are about equality + syntax, not value/reference kind.

## Alternatives

1. **Switch to `Point[]`.** Arrays have `ldelema` semantics, so in-place mutation works. Viable when you know the size up front and don't need `List<T>`'s growth.
2. **Make `Point` immutable and replace.** Remove setters, add a `With(int x, int y)` method that returns a new struct. `list[0] = list[0].With(x: 42, y: list[0].Y);`. Eliminates the class of bug by eliminating mutability. Modern C# idiom, especially for records.
3. **Custom `ref`-returning indexer.** If you own the collection, you can expose `public ref T this[int index] => ref _buffer[index];`. Gives array-like mutation with growth semantics. Used inside `Span<T>` and some perf-sensitive collections.

## Follow-up Questions

- If `Point` is 32 bytes and your list has a million entries, what's the allocation difference between `List<Point>` (struct) and `List<Point>` (class)? Estimate GC impact.
- `foreach (var p in list) p.X = 42;` — will this mutate the list? Why / why not?
- Explain the rule *"mutable structs are evil"* in terms of the mechanics above. When is it OK to violate it?
- Show how `CollectionsMarshal.AsSpan` can crash the runtime if misused.

## Common Mistakes

- Reaching for `class` the moment you hit CS1612, without considering read-mutate-writeback.
- Declaring an immutable struct (no setters) but then holding references to *copies* and expecting them to stay in sync.
- Using `CollectionsMarshal.AsSpan` and then calling `list.Add(...)` while still holding the span — the buffer may have been reallocated, leaving the span pointing at garbage.
- Assuming `foreach` gives you a reference. For structs, the iteration variable is a fresh copy every iteration.
