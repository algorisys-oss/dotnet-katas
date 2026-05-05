---
id: core/012-gc-allocations
title: "Cut allocations in this CSV summariser — every batch parks 96 KB on the Large Object Heap"
topic: core
subtopic: gc
difficulty: senior
companies: []
tags: [gc, allocation, loh, span, arraypool]
estimated_minutes: 30
---

## Problem

Production traces show this method allocates ~150 KB per call. With 200 calls/second, that's 30 MB/s of garbage — gen-2 GCs every 4 seconds, p99 latency spikes correlate.

```csharp
public static long SumColumn(string csv, int column)
{
    long total = 0;
    var lines = csv.Split('\n');                 // string[N], lands on LOH for large N
    foreach (var line in lines)
    {
        var parts = line.Split(',');             // another string[] per row
        total += int.Parse(parts[column]);       // string allocation per cell
    }
    return total;
}
```

Tag every allocation. Then rewrite to ship zero allocations on the hot path. Explain why the rewrite avoids the Large Object Heap entirely.

## Clarifying Questions

- How big are the inputs — 100 rows, 100k, 100M? LOH boundary effects only matter at scale.
- Is the CSV in memory or streamed from disk/network? Span over a string is different from `Stream.Read`.
- Do we need the columns-by-name (header parsing), or is `columnIndex` enough?
- What's the .NET version? `int.Parse(ReadOnlySpan<char>)` is .NET Core 2.1+; `MemoryExtensions.IndexOf` is .NET Standard 2.1+.

## Solution

```csharp
public static long SumColumnFast(string csv, int columnIndex)
{
    long total = 0;
    ReadOnlySpan<char> remaining = csv.AsSpan();

    while (!remaining.IsEmpty)
    {
        int newline = remaining.IndexOf('\n');
        ReadOnlySpan<char> line = newline < 0 ? remaining : remaining[..newline];
        remaining = newline < 0 ? ReadOnlySpan<char>.Empty : remaining[(newline + 1)..];
        if (line.IsEmpty) continue;

        int seen = 0;
        while (!line.IsEmpty)
        {
            int comma = line.IndexOf(',');
            ReadOnlySpan<char> col = comma < 0 ? line : line[..comma];
            if (seen == columnIndex)
            {
                total += int.Parse(col);
                break;
            }
            seen++;
            line = comma < 0 ? ReadOnlySpan<char>.Empty : line[(comma + 1)..];
        }
    }
    return total;
}
```

`ReadOnlySpan<char>` is a stack-only struct that points into the original `string`. Slicing creates new spans without copying or allocating. `int.Parse(ReadOnlySpan<char>)` parses directly from the span. Zero managed allocations on the hot path; the only objects created are the input string and the JIT-compiled method.

## Walkthrough

**Where the broken version allocates.** Three allocation sites, escalating in cost:

```text
csv.Split('\n')
  → allocates a string[] of N+1 elements
  → for each line, allocates a NEW string (substring of csv)
    → each new string copies the line characters into a fresh char[]

For 12,000 rows:
  string[] header = 24 bytes
  string[] backing storage = 12,000 * 8 = 96,000 bytes  ← over LOH threshold
  per row: ~30 char/row * 2 bytes = 60 bytes per string  → 720 KB of substring data

line.Split(',') per row
  → another string[] per row × 12,000 rows
  → another set of substrings × N columns × 12,000 rows

int.Parse(parts[column])
  → allocates internally for the slice and the parse-state struct (smaller, but every-row)
```

**The Large Object Heap.** Any single object ≥ 85,000 bytes goes to LOH. The `string[]` from `Split` is a single object whose size is `header(24) + length-prefix(4) + 8 * N` (on 64-bit). At `N ≥ 10,624`, the array crosses the LOH threshold.

LOH has two production-significant properties:

1. **Not compacted by default.** Allocations and frees fragment the heap. Subsequent large allocations may need to find a fragmentation-free hole, or trigger a heap expansion.
2. **Collected only with gen-2.** Gen-2 collections are the slowest — they walk the entire reachable graph. A single LOH allocation per request, if your request rate is high enough, schedules gen-2 collections that pause the whole process.

```text
Allocation per call:
  Broken:
    1 × string[] of 12,000 → 96 KB on LOH                ← gen-2 pressure
    12,000 × string         → ~720 KB of small-object heap (gen 0)
    12,000 × string[]       → ~12 × 12,000 = 144 KB on small-object heap
    Total per call: ~1 MB across hundreds of objects

  Fast (Span-based):
    0 heap allocations on the hot path
    The input string is reused (caller's responsibility)
```

Verify with `GC.GetAllocatedBytesForCurrentThread()` — see the kata's `Fast_method_allocates_dramatically_less_than_broken` test. Run on .NET 9, the broken version allocates 800 KB+ per call; the fast version allocates < 100 bytes (effectively zero — only int boxing inside `Math.Max` if any).

**Why `ReadOnlySpan<char>` is allocation-free.**

```csharp
ReadOnlySpan<char> line = csv.AsSpan(start, length);
```

A `ReadOnlySpan<T>` is a *ref struct* — by language rule, it can only live on the stack. Internally it's `(ref T pointer, int length)`. `csv.AsSpan()` returns a `ReadOnlySpan<char>` that points into the existing `string`'s character buffer; no copy, no allocation. Slicing (`line[..n]`) returns a new ref struct with the same pointer and a shorter length. Pure stack work.

The constraint: ref structs cannot be captured in lambdas, stored in fields of regular classes, used across `await`, or boxed. They're a "this stays on the stack only" contract enforced by the compiler.

**ArrayPool for genuinely-buffered work.** When you actually need a working buffer (parsing into a char[], building intermediate state), use `ArrayPool<T>.Shared`:

```csharp
char[] buffer = ArrayPool<char>.Shared.Rent(4096);
try { /* use buffer */ }
finally { ArrayPool<char>.Shared.Return(buffer); }
```

`Rent(n)` returns an array *at least* n long, often larger (powers of 2 up to 1MB). The pool maintains a per-thread cache of recently-returned arrays, falling back to a global lock-protected pool. For arrays ≥ 1MB it goes through the global pool only.

`Return` is mandatory in `finally`. Forgetting it doesn't leak (GC will collect eventually) but defeats the pool — subsequent rents allocate fresh.

## Tradeoffs

- **Span-based parsing is the right answer for in-memory data.** Stream-backed data needs `Pipe`/`PipeReader` or `ReadOnlySequence<byte>` — same span semantics, multi-buffer.
- **`Span<char>` doesn't survive `await`.** If you need async I/O followed by parsing, stage the read into a `Memory<char>` (heap-backed but cacheable) and convert to span only inside synchronous chunks.
- **Readability cost.** `Span` slicing reads less linearly than `string.Split`. Reviewers must understand why slicing is free.
- **Premature span-ification.** If `Split` runs once at startup over a config file, the broken version is fine — measure first.
- **`ArrayPool` is not free.** Rent/Return have lock overhead. For very small buffers (< 1KB) and infrequent calls, plain `new char[N]` may be faster.

## Alternatives

1. **`string.Create<TState>(int length, TState state, SpanAction<char, TState>)`** — when you must produce a `string`, allocate the final string directly without intermediate buffers.
2. **`System.IO.Pipelines`** — for stream-backed parsing without buffer copies. The right choice when CSV comes from network/file.
3. **`Utf8Parser`** — parse directly from `ReadOnlySpan<byte>` without char decoding. Best for log/CSV pipelines that read bytes from disk.
4. **`CsvHelper` / `Sylvan.Data.Csv`** — production-grade CSV libraries with their own optimised paths. Don't reinvent unless you're benchmarking.

## Follow-up Questions

- Why does `ref struct` enforce stack-only? What goes wrong if a `Span<T>` is heap-stored?
- The fast version still calls `int.Parse` which "allocates internally" — what does it actually allocate, and why is it negligible compared to substring allocation?
- How would you parallelise the fast version across CPU cores? (Hint: Span doesn't survive thread boundaries naturally.)
- What's the LOH threshold for `byte[]`? When does .NET 5+'s Pinned Object Heap (POH) come into play?
- Why does `ArrayPool<T>.Shared.Rent(4096)` sometimes return a 4097-long array, never 8192?

## Common Mistakes

- "Replacing strings with spans" but keeping `Split('\n')` — the span returned by `Split` allocates the same array.
- Forgetting `Return` on rented buffers in `finally`. Pool starvation under load.
- Renting tiny buffers from the pool — overhead exceeds the saved allocation.
- `Span<T>` captured in a lambda. Compile error, but the workaround (copy to array) defeats the point.
- Assuming `StringBuilder` is allocation-free. It allocates a backing buffer that grows; for hot loops, prefer `DefaultInterpolatedStringHandler` (.NET 6+) with stackalloc'd scratch.
