---
id: "phase-04/002-span-and-avoiding-copies"
title: "Span<T>: A Window, Not a Copy"
phase: 4
sequence: 2
difficulty: "advanced"
tags: ["span", "memory", "allocations", "stackalloc"]
prerequisites: ["phase-04/001-how-the-gc-decides"]
estimated_minutes: 13
---

## Concept

`Substring`, `Split`, `ToArray`, and `Skip().Take().ToArray()` all answer the question
"give me part of this data" by **allocating and copying**. Parsing a 200-byte log line into
six fields with `Split` allocates seven objects to represent data you already had.

`Span<T>` is a `ref struct` holding a managed pointer and a length. Slicing one produces
another span over **the same memory** — no allocation, no copy, and bounds-checked. It can
point at an array, at a string, at `stackalloc` memory, or at unmanaged memory, so one API
covers all four.

The catch is deliberate: because a `Span<T>` can point at the stack, it can never outlive
the frame that made it. The compiler enforces that by forbidding it as a field of a class,
as a generic argument, in an `async` method across an `await`, or in a lambda closure. When
you need those, `Memory<T>` is the heap-safe counterpart you convert to a span on use.

## Key Insight

> Slicing a span is arithmetic on a pointer and a length. Slicing a string is an allocation
> plus a memcpy.

:::visual span-window

## Experiment

```csharp
var line = "2024-08-11T09:15:00Z,checkout,318,ok";

var before = GC.GetAllocatedBytesForCurrentThread();
for (var i = 0; i < 100_000; i++)
{
    var parts = line.Split(',');
    _ = int.Parse(parts[2]);
}
Console.WriteLine($"Split       : {GC.GetAllocatedBytesForCurrentThread() - before:N0} bytes");

before = GC.GetAllocatedBytesForCurrentThread();
for (var i = 0; i < 100_000; i++)
{
    ReadOnlySpan<char> span = line;
    var third = span;
    for (var field = 0; field < 2; field++) third = third[(third.IndexOf(',') + 1)..];
    _ = int.Parse(third[..third.IndexOf(',')]);
}
Console.WriteLine($"Span        : {GC.GetAllocatedBytesForCurrentThread() - before:N0} bytes");

// stackalloc + span: a scratch buffer with no heap involvement at all.
Span<char> buf = stackalloc char[16];
var written = 0;
foreach (var c in "hello world") if (c != ' ') buf[written++] = char.ToUpperInvariant(c);
Console.WriteLine(new string(buf[..written]));

// A span aliases its source — writing through it mutates the original array.
var nums = new[] { 1, 2, 3, 4, 5 };
Span<int> middle = nums.AsSpan(1, 3);
middle[0] = 99;
Console.WriteLine(string.Join(",", nums));
```

## Expected Output

```
Split       : 22,405,792 bytes
Span        : 0 bytes
HELLOWORLD
1,99,3,4,5
```

Zero. Not "fewer" — the span version allocates nothing at all, because every slice is a
recalculated pointer and length over the original string's memory. And the last line proves
the aliasing: writing to `middle[0]` changed `nums[1]`.

## Challenge

1. Write a method `static bool TryParseCsvInt(ReadOnlySpan<char> line, int column, out int value)`
   with no allocations. Verify with `GC.GetAllocatedBytesForCurrentThread()`.
2. Try to store a `Span<int>` in a class field. Read the compiler error. Then do it with
   `Memory<int>` and call `.Span` at the point of use. Why is that safe?
3. `stackalloc` a 1,000,000-element span. What happens, and what is the practical size limit
   (hint: it is about the thread's 1 MB stack)?

## Deep Dive

`ReadOnlySpan<char>` is the reason modern BCL parsing is allocation-free. `int.Parse`,
`DateTime.TryParse`, `Utf8Formatter`, and `string.Create` all have span overloads, so a
parsing path can go from bytes to values without ever materialising an intermediate string.

`ArrayPool<T>.Shared` covers the case span cannot: a buffer that is too large for the stack
or must outlive the frame. `Rent` gives you an array **at least** the size you asked for —
always use the length you requested, not `array.Length` — and `Return` puts it back. Failing
to return is not a leak, just a lost optimisation; returning twice, or using the array after
returning it, is a real and very confusing bug.

`ref struct` restrictions are a language-level lifetime proof, not an arbitrary limitation.
`Span<T>` may point into the stack; if it could be stored on the heap or captured in a
closure, the pointer could outlive the frame and you would have a dangling pointer in safe
C#. `scoped` and the `ref` safety rules in C# 11 make the analysis more precise, but the
principle is unchanged.

## Common Mistakes

- **Forgetting a span aliases its source.** Writing through a span mutates the array you
  sliced it from. Use `ReadOnlySpan<T>` unless you mean to write.
- **Using `array.Length` on a pooled array.** `Rent(100)` may hand back 128 elements.
- **Reaching for `Span<T>` everywhere.** It shines in parsing, serialisation, and buffer
  manipulation. In ordinary business logic it adds friction for no measurable gain.
- **Expecting `Substring` to be free because "strings are immutable".** Immutable means it
  cannot change, not that slicing it is free.
