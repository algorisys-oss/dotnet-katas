---
id: patterns-dsa-perf/004-span-of-t-zero-alloc-parser
title: "Parse one CSV line into three numbers without allocating a single object"
topic: patterns-dsa-perf
subtopic: memory
difficulty: senior
companies: [Microsoft]
tags: [span, ros-char, allocations, parsing, performance]
estimated_minutes: 25
---

## Problem

You're on a hot path that parses millions of small CSV lines of the shape `"12,34,56"` into `(int, int, int)`. The existing code is:

```csharp
public static (int a, int b, int c) Parse(string line)
{
    var parts = line.Split(',');
    return (int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]));
}
```

1. How many allocations does `Parse` produce per call? Identify each.
2. Rewrite it so it allocates nothing on the heap (beyond what the JIT may stack-spill).
3. Prove the zero-allocation claim. Write the micro-benchmark outline.
4. When is chasing zero-alloc wrong?

## Clarifying Questions

- Is the input always exactly 3 integers comma-separated? Or do we need error handling?
- Can we have ASCII bytes instead of chars (coming from a `Stream`)? `Utf8Parser` is faster than `int.TryParse(Span<char>)`.
- Does the method sit inside a pipeline that already hands us a `ReadOnlySpan<char>`, or must we accept a `string` for callers' convenience?

## Solution

```csharp
public static (int a, int b, int c) Parse(ReadOnlySpan<char> line)
{
    var first = line.IndexOf(',');
    if (first < 0) throw new FormatException("missing ','");

    var rest = line[(first + 1)..];
    var second = rest.IndexOf(',');
    if (second < 0) throw new FormatException("missing second ','");

    var a = int.Parse(line[..first]);
    var b = int.Parse(rest[..second]);
    var c = int.Parse(rest[(second + 1)..]);
    return (a, b, c);
}
```

Convenience overload for callers with a `string`:

```csharp
public static (int a, int b, int c) Parse(string line) => Parse(line.AsSpan());
```

## Walkthrough

**Allocations in the broken version:**

1. `line.Split(',')` → **a `string[]`** holding three substrings. The array itself is 1 alloc, plus 3 `string`s (each header + chars) → **4 heap allocations**.
2. `int.Parse(string)` → the `string` allocation was already counted.
3. The return tuple `(int,int,int)` is a value type — lives on the stack, no alloc.

Total: **4 heap allocations** per call, at least ~120 B of garbage. At 1M calls/sec, that's ~120 MB/s of gen-0 pressure.

**Allocations in the fixed version:**

1. `line.AsSpan()` — `ReadOnlySpan<char>` is a `ref struct`. Stack only. No alloc.
2. `IndexOf(',')` on a `Span<char>` — intrinsic, vectorised, no alloc.
3. `line[..first]` — returns `ReadOnlySpan<char>` (a slice, same underlying memory). No alloc.
4. `int.Parse(ReadOnlySpan<char>)` — an overload that parses directly from chars without constructing an intermediate `string`. No alloc.

Total: **0 heap allocations**.

```text
Broken:
                heap
  ────────
  string[] ─────► ["12", "34", "56"]
                    │       │       │
                    ▼       ▼       ▼
                 string   string   string

Fixed:
  stack:   ReadOnlySpan<char>{ ptr=...&line[0], length=8 }
           └── slices create new spans pointing into the SAME chars
  heap:    (nothing)
```

**`ReadOnlySpan<char>` is a `ref struct`.** That restricts it: can only live on the stack, cannot be a field of a class, cannot cross `async`/`await`. These restrictions are the point — they make the lifetime of the pointer trivially tied to a stack frame, so the compiler can prove safety without a heap allocation.

**Proof via `BenchmarkDotNet`.** `[MemoryDiagnoser]` reports per-operation allocations:

```csharp
[MemoryDiagnoser]
public class ParseBench
{
    private string _line = "123,456,789";

    [Benchmark] public (int,int,int) Broken() => BrokenParse(_line);
    [Benchmark] public (int,int,int) Fixed()  => CsvParser.Parse(_line);
}
```

The "Allocated" column will show `96 B` for broken, `-` (zero) for fixed.

**When zero-alloc is wrong.** If the method runs 100 times per second, you saved 12 KB/s of garbage — imperceptible. The fixed version is ~10% more complex to read and requires callers to understand `ReadOnlySpan<char>`. The refactor pays off on hot paths handling gigabytes of input; it's noise on cold paths.

## Tradeoffs

- **`Span<T>` restrictions** (no capture in lambdas / async / classes) force specific API shapes. If the hot path must cross an async boundary, you can't hold the span across the await — either do the work before the await, or copy to a buffer.
- **Convenience overloads.** Ship both `Parse(string)` and `Parse(ReadOnlySpan<char>)`. The string overload delegates to the span overload via `AsSpan()`. Callers pick their cost.
- **Error paths may still allocate.** Throwing `new FormatException(...)` allocates an exception object. If you expect many rejections, return `bool TryParse(...)` to avoid the allocation on the failure path.
- **`Utf8Parser`** (ASCII bytes instead of chars) is a further 2× on some paths and matches networking-byte-stream sources perfectly. Same `Span`-based API, on `ReadOnlySpan<byte>`.

## Alternatives

1. **`int.TryParse(ReadOnlySpan<char>, out int)`** — returns false on malformed input instead of throwing. Use for untrusted input.
2. **`Utf8Parser.TryParse(ReadOnlySpan<byte>, out int, out int consumed)`** — for byte streams; eliminates the UTF-8 decode to `char`.
3. **`StringTokenizer` / custom SplitEnumerator** — state-machine pattern over a span, returns each segment without allocating a list. Cleaner for 10+ columns.
4. **`System.IO.Pipelines` + custom reader** — for stream-based input where you never materialise the string at all. Most scalable; heaviest machinery.

## Follow-up Questions

- What's the ASM difference between `Span<char>.IndexOf(',')` and a hand-rolled `for` loop on modern .NET? (Hint: SIMD.)
- Show how you'd adapt `Parse` to a `ReadOnlySpan<char>` with N (variadic) columns without allocating.
- Why can't you store a `ReadOnlySpan<char>` in a `Task<T>`? What's the safe async equivalent?
- Trace: does `line.AsSpan()` actually allocate? What about `"hello".AsMemory()`? What about `Array.AsSpan()`?
- How would you implement a `Zero-alloc` CSV parser that respects quoted fields containing commas?

## Common Mistakes

- Replacing `Split` with span but still calling `.ToString()` on each slice for `int.Parse(string)`. Undoes the win.
- Using `Memory<T>` when `Span<T>` would do. `Memory<T>` has heap lifetime and can cross async; `Span<T>` is stack-only and faster — use `Span` unless you need the extra.
- Storing a `Span<T>` inside a `Task` closure. Compile error — but tempting via `unsafe` tricks; never do it.
- Mixing string-slicing and span-slicing in the same method "for readability". You re-introduce allocations in subtle places.
- Claiming "zero-alloc" without a `[MemoryDiagnoser]` run to prove it.
