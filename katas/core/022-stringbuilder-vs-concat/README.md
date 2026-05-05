---
id: core/022-stringbuilder-vs-concat
title: "StringBuilder vs string concatenation — when each one is right"
topic: core
subtopic: strings
difficulty: junior
companies: []
tags: [string, stringbuilder, allocation, performance, immutability]
estimated_minutes: 12
---

## Problem

Beginner / fresher question:

> "In a loop that builds a long CSV line for export, why is `StringBuilder` often preferred over repeated string concatenation?"

Build:

1. A bad-loop version that uses `result += ...` in a foreach.
2. A `StringBuilder`-based version that produces the same output.
3. A short fixed-count concatenation that's perfectly fine without `StringBuilder`.

Then prove the allocation difference with a real measurement, and answer "should I always use `StringBuilder`?".

## Clarifying Questions

- How many concatenations? Two or three is fine; thousands isn't.
- Is the size known? Pre-sizing the StringBuilder avoids reallocations.
- Will the result be very large (> 85,000 bytes)? That lands on the LOH; affects perf even with StringBuilder.
- Are we on .NET 6+? Compiler optimisations changed the landscape — most "obvious" small concatenations are already optimal.

## Solution

```csharp
// BAD — quadratic work and N intermediate strings.
public static string ConcatLoop(IEnumerable<string[]> rows)
{
    string result = "";
    foreach (var row in rows)
    {
        result += string.Join(",", row);
        result += "\n";
    }
    return result;
}

// GOOD — one growing buffer; one final string allocation.
public static string StringBuilderLoop(IEnumerable<string[]> rows)
{
    var sb = new StringBuilder();
    foreach (var row in rows)
    {
        sb.AppendJoin(',', row);
        sb.Append('\n');
    }
    return sb.ToString();
}

// FINE — fixed small count. Compiler emits one string.Concat call.
public static string ThreeStringsConcat(string a, string b, string c) =>
    a + " " + b + " " + c;
```

## Walkthrough

### Why concat in a loop is slow

`string` is immutable in .NET. Every `+=` creates a **new** string by allocating a fresh `char[]` and copying both sides into it.

```text
Iteration 1:  result = "" + "row1\n"
              → new string("row1\n"), 5 chars allocated.

Iteration 2:  result = "row1\n" + "row2\n"
              → new string("row1\nrow2\n"), 10 chars allocated; old discarded.

Iteration 3:  result = "row1\nrow2\n" + "row3\n"
              → new string("row1\nrow2\nrow3\n"), 15 chars allocated.
...
Iteration N:  N*L chars allocated this iteration.
```

Total work is `O(N²)`: each new string copies the entire previous result. For 5000 rows of ~10 chars, that's ~125 million char-copies and ~5000 garbage strings on the heap. Gen-0 GCs fire repeatedly mid-loop.

The kata's `StringBuilder_allocates_dramatically_less_than_concat_loop_for_large_input` test verifies this with `GC.GetAllocatedBytesForCurrentThread()` — concat allocates 3×+ StringBuilder for 2000 rows. The factor grows worse as N grows.

### Why StringBuilder fixes it

`StringBuilder` holds a mutable internal `char[]` and grows it geometrically (default ~2×) when full. Each `Append` writes into the existing buffer; no new strings are created.

```text
Iteration 1:  buffer length 16 (default starting cap), wrote 5 chars.
Iteration 2:  wrote 5 more chars into the same buffer.
...
Iteration N:  if buffer fills, allocate a new buffer 2× the size and copy.
              Geometric growth → log(N) reallocations total, not N.

ToString():  one final string allocation that copies the buffer's used portion.
```

Total work for 5000 rows of 10 chars: log₂(50000/16) ≈ 12 reallocations + one final string. Dramatically less.

### When concat is fine — and the modern compiler

For a **small, known number of pieces**, the C# compiler optimises:

```csharp
return a + " " + b + " " + c;
```

is rewritten by the compiler as `string.Concat(a, " ", b, " ", c)` — a single call with a single allocation. Equivalent to what you'd write with `StringBuilder` plus a final `ToString`. No advantage to using a builder here.

Same for interpolated strings (.NET 6+):

```csharp
$"User {user} placed order {orderId}"
```

becomes a `DefaultInterpolatedStringHandler` chain that builds directly into a stackalloc'd buffer for short cases, or pooled char arrays for longer ones. Highly optimised.

The "always use StringBuilder" advice is **outdated** — it was for early .NET Framework when these compiler optimisations didn't exist. In modern .NET:

- **Fixed, small (≤ ~5 pieces)**: use concat or interpolation.
- **In a loop / unbounded count**: use `StringBuilder`.
- **Building character-by-character or with conditional pieces**: use `StringBuilder`.

### Pre-sizing for known approx output

```csharp
var sb = new StringBuilder(capacity: approxBytes);
```

If you know roughly how big the result will be (e.g., 1000 rows × 50 chars = 50k), pass `capacity` to skip the doubling sequence. One allocation up front, no reallocation mid-loop.

Don't pass too much — over-sizing wastes memory. Don't agonise; getting within 2× is fine.

### `StringBuilder.AppendJoin` for delimited writes

```csharp
sb.AppendJoin(',', row);
```

Equivalent to writing `sb.Append(row[0]).Append(',').Append(row[1])...` but cleaner and slightly faster because it avoids per-element method calls. Use it whenever you'd write a manual `for` + delimiter check.

### When to skip StringBuilder for streaming output

If the output goes to a `Stream` (file, HTTP response, network), don't build the string at all:

```csharp
// Don't:
var s = sb.ToString();
await response.WriteAsync(s);

// Do:
await response.WriteAsync(row);   // multiple times, no intermediate string
```

The framework streams bytes directly; you skip both the `StringBuilder` buffer and the final string allocation.

For very large output (CSV/JSON exports), use `Utf8JsonWriter` or write directly to `PipeWriter` for zero-allocation writes.

## Tradeoffs

- **StringBuilder pays its overhead beyond ~3-5 concatenations.** Below that, plain concat is faster.
- **Pre-sizing helps** when the output size is known. Don't bother if you have no idea.
- **For streaming destinations**, neither concat nor StringBuilder is the right answer — write directly to the stream.
- **Don't over-engineer.** `$"hello {name}"` is fine; nobody needs `StringBuilder` for an interpolated greeting.

## Alternatives

1. **`string.Join(",", parts)`** — when you have an `IEnumerable<string>` and want a single delimited result. Compiler optimises this internally.
2. **`string.Create<TState>(int length, TState state, SpanAction<char, TState>)`** — write directly into a new string's backing storage. Ultimate zero-extra-copy. Niche.
3. **`Utf8JsonWriter` / `PipeWriter`** — for streaming structured output. Skip strings entirely.
4. **`DefaultInterpolatedStringHandler`** (.NET 6+) — what `$""` compiles to. Use directly only for very specific stack-allocation goals.

## Follow-up Questions

- For three concatenations, does the compiler really emit one `string.Concat` call? (Yes — verify with `sharplab.io`.)
- Why is `StringBuilder` not thread-safe? When does this matter?
- A loop concatenates inside a `try/catch` that runs once. Is concat or StringBuilder better?
- What's the difference between `StringBuilder.ToString()` and `StringBuilder.ToString(start, length)`?
- For 1 GB of output, what would you use instead of either? (Stream-based writer.)

## Common Mistakes

- Using `+=` in a loop "because the compiler optimises everything now" — it doesn't, and the allocations show up in production memory profiles.
- Reaching for `StringBuilder` for two-string concatenations — overhead, no benefit.
- Forgetting `ToString()` and trying to use a `StringBuilder` instance where a `string` is required.
- Building a multi-MB string when the destination is a `Stream` — skip the intermediate string.
- Pre-sizing the `StringBuilder` to a tiny capacity then appending megabytes — defeats the optimisation.
