---
id: core/023-ref-out-parameters
title: "ref vs out vs in: when to use each, and why most modern APIs avoid them"
topic: core
subtopic: language
difficulty: junior
companies: []
tags: [ref, out, in, parameter-modifier, language-fundamentals]
estimated_minutes: 15
---

## Problem

Beginner / Junior question:

> "Differentiate `ref` and `out` with a method example."

Build small examples of each, then explain:

- Why `out` exists alongside `ref` (it's not redundant).
- Why most modern .NET APIs prefer **tuple returns** over `out` parameters.
- What `in` adds to the picture.

## Clarifying Questions

- Are we modifying a value type (`int`, `struct`) or a reference type (`string`, class instance)?
- Is the method's return value already used? Affects whether `out` is the natural fit.
- Is performance critical (large struct passed read-only)? `in` matters then.
- C# 7+ in scope? Tuple returns and discard patterns simplify many call sites.

## Solution

```csharp
// ref: caller must initialise; method may read AND write.
public static void Increment(ref int counter) => counter++;

// out: method MUST assign before returning; caller's variable starts uninitialised.
public static void DivMod(int dividend, int divisor, out int quotient, out int remainder)
{
    quotient = dividend / divisor;
    remainder = dividend % divisor;
}

// Modern alternative: tuple return. Cleaner at call sites.
public static (int Quotient, int Remainder) DivModTuple(int dividend, int divisor) =>
    (dividend / divisor, dividend % divisor);

// in: pass-by-reference, but read-only. For large structs.
public static double Distance(in Point a, in Point b) => Math.Sqrt(...);
```

## Walkthrough

### Pass-by-value (the default)

```csharp
public static void IncrementByValue(int counter) => counter++;

int x = 5;
IncrementByValue(x);   // x is still 5
```

C# is pass-by-value by default. The method gets a *copy*; mutating it doesn't affect the caller. For value types (int, struct), the copy is the bytes. For reference types (string, class), the copy is the **pointer**, so the method sees the same object but can't reassign the caller's variable to a different object.

### `ref`: read AND write the caller's variable

`ref` says "this parameter is the same storage as the caller's variable":

```csharp
public static void Increment(ref int counter) => counter++;

int x = 5;
Increment(ref x);    // x is now 6
```

Both at the call site (`ref x`) and the parameter declaration (`ref int counter`). The compiler enforces:

- Caller's variable **must be initialised** before the call. `ref x` won't compile if `x` was never assigned.
- Method may both read and write the parameter.
- The method's writes are visible to the caller.

For reference types, `ref` lets the method **reassign** the caller's variable to a different object:

```csharp
public static void ReplaceWithUpper(ref string s) => s = s.ToUpperInvariant();

string g = "hello";
ReplaceWithUpper(ref g);   // g is now "HELLO" (a new string)
```

Without `ref`, `s = s.ToUpperInvariant()` inside the method only rebinds the local copy of the pointer; the caller's `g` stays unchanged.

### `out`: method writes, caller doesn't initialise

`out` says "I'll write to this; you don't need to initialise":

```csharp
public static void DivMod(int n, int d, out int q, out int r)
{
    q = n / d;
    r = n % d;
}

DivMod(17, 5, out var quotient, out var remainder);   // both assigned now
```

Compiler enforces:

- Caller variables don't need to be initialised before the call.
- Method **must** assign every `out` parameter on every code path before returning. Compile error if you forget.
- The pre-call value (if any) is **not** visible to the method.

### Why both exist

Could `ref` cover both cases? In principle yes. But:

- **Caller intent**: `ref` says "the existing value matters". `out` says "ignore my variable; just give me a value". These are different contracts.
- **Compiler help**: with `out`, the compiler can detect "you forgot to write to this parameter"; a real bug class. With `ref`, the method might just read.
- **Documentation**: when you see `out` at a call site, you know the variable is being assigned, not modified.

### `out` and the "Try" pattern

The most common `out` pattern in the BCL:

```csharp
if (int.TryParse(input, out var n))
{
    Console.WriteLine($"parsed {n}");
}
```

The pattern: `bool TryX(input, out result)`. Returns true on success, false on failure. The success path's `out` value is the result; the failure path's `out` value is `default(T)`. Allows expressing "may fail" without throwing exceptions for expected failures.

This is the *one* case where `out` consistently wins over alternatives: pattern-matching `out var` directly inside an `if` is concise.

### Why most modern code avoids `out`

For multi-return cases that aren't "may fail":

```csharp
// Older: out parameters, awkward at the call site.
DivMod(17, 5, out var q, out var r);

// Modern: tuple return, deconstruction.
var (q, r) = DivModTuple(17, 5);
```

Tuple returns:

- Read top-down at the call site (no flow analysis needed).
- Compose with LINQ: `list.Select(x => DivModTuple(x.A, x.B))`.
- Allow named tuple elements: `(int Quotient, int Remainder)` is self-documenting.
- Don't need separate variable declarations.

Reach for `out` only when:

- You're matching an existing API (`TryParse`, `TryGetValue`).
- You need to mix "did it work?" boolean with "the value" cleanly inside an `if`.

For everything else, return a tuple.

### `in`: pass-by-reference but read-only

```csharp
public static double Distance(in Point a, in Point b) => ...;
```

`in` passes the parameter by reference (no copy of large structs) but enforces read-only inside the method. The compiler refuses any mutation through the `in` parameter. Use case:

- Large `readonly struct` (16+ bytes) where copying every call costs CPU.
- The method only needs to read the value, not mutate it.

For small structs (`int`, `Guid`, `(int, int)`), copy is fine: `in` adds zero benefit. For large structs (`Matrix4x4`, big domain types), `in` skips the copy. Modern Span-heavy APIs use `in ReadOnlySpan<byte>` extensively.

### What about reference types and `ref`?

`ref string`, `ref List<int>`, etc. are valid. They let the method **rebind** the caller's variable to a different object:

```csharp
ref string s         // method can do s = "new"; caller sees the new string.
string s             // method's `s = "new"` only rebinds locally.
```

Rare in real code. If you find yourself wanting this, ask whether the design should return a new value instead.

### `ref` returns and `ref` locals (advanced)

C# 7+ added `ref` returns and `ref` locals: a method can return a reference into a struct field or array element, letting the caller mutate it directly. Niche; mostly used in performance-critical libraries (Span<T> internals, math libraries).

```csharp
public ref int Find(int[] arr, int target)
{
    for (int i = 0; i < arr.Length; i++)
        if (arr[i] == target) return ref arr[i];
    throw new KeyNotFoundException();
}

ref int found = ref Find(arr, 5);
found = 99;     // mutates arr in place
```

Avoid in application code. Mention only if interviewer probes deep.

## Tradeoffs

`out` and `ref` are not interchangeable, and the difference is a contract rather than a mechanism. Both alias the caller's storage. `ref` says the incoming value matters, so the compiler demands it be initialised first. `out` says it does not, so the compiler instead demands the method assign it on every path. That second rule is what `out` earns its keep with: forgetting to set a result is a real bug class, and with `out` it does not compile.

Tuples beat `out` for ordinary multi-value returns, and every reason is at the call site. `var (q, r) = DivModTuple(17, 5)` reads top to bottom, names its elements, and composes inside a `Select`. `DivMod(17, 5, out var q, out var r)` needs the reader to know that arguments three and four are outputs, and it will not compose with LINQ at all. Return a tuple unless something specific stops you.

The Try-pattern is that specific something. `if (int.TryParse(input, out var n))` puts the success check and the value into one expression, and no tuple form is as tidy. Use `out` when you are matching that shape or an existing BCL API, and not otherwise.

`in` is a performance tool with a narrow window. It passes by reference to skip a copy, which pays off on a `readonly struct` of 16 bytes or more and is worthless on an `int`, where the indirection costs more than the copy it avoids. `ref` returns and `ref` locals are the same story further along the curve: real tools for `Span<T>`-shaped library code, and a smell in application code, where wanting to mutate the caller's variable in place usually means the method should return a new value instead.

## Alternatives

1. **Tuple returns.** `(T1, T2)` deconstruct cleanly. The default modern choice.
2. **Result/Either types.** `Result<T, Error>` from libraries like `OneOf` or `LanguageExt`. Cleaner than out for "may fail" beyond TryParse pattern.
3. **Custom struct return.** `OperationResult` with `Success`, `Value`, `Error`. Useful when you want named fields without the Tuple syntax.
4. **Pattern matching with `is` patterns.** `if (TryGet(key, out var v) && v.IsValid)` chains nicely.

## Follow-up Questions

- Why does `int.TryParse` use `out` instead of returning a `(bool, int)` tuple? (Historical, predates tuples in .NET.)
- What happens if a method declared `out` doesn't assign on every path? (Compile error.)
- Why isn't `ref` allowed in `async` methods? (Hint: state machine spans suspensions; `ref` semantics break across `await`.)
- For a 64-byte struct, is `in` faster than passing by value? (Yes, measure.)
- Can `out` be used with overloads to disambiguate? (Yes, `Foo(int)` and `Foo(out int)` are different methods.)

## Common Mistakes

- Using `out` for a happy-path return when a tuple is cleaner.
- Forgetting to assign `out` on every code path: compile error, but often confusing.
- Using `ref` for reference types thinking it'll make the method "see the same object"; that already happens with normal pass-by-value for reference types.
- `ref` parameter for a method that never writes: should be `in` (or just by-value for small types).
- Trying to use `out` / `ref` in `async` methods: compile error.
- `(string, int) Foo()` returning unnamed tuple: readers can't tell which is which. Always name the elements: `(string Name, int Age)`.
