---
id: core/002-boxing-hotpath
title: "Find and eliminate the boxing in this logger — the GC is burning 40% CPU under load"
topic: core
subtopic: memory-model
difficulty: mid
companies: [Microsoft, Razorpay, Amazon]
tags: [boxing, allocation, gc, struct, perf]
estimated_minutes: 20
---

## Problem

An interviewer hands you this `HotLogger` used from an ASP.NET Core request path:

```csharp
public static class HotLogger
{
    public static void Log(int userId, int statusCode, object payload, DateTime at)
    {
        var msg = "user=" + userId
                + " status=" + statusCode
                + " payload=" + payload
                + " at=" + at.ToString("O");
        Console.WriteLine(msg);
    }
}

// Called per request:
HotLogger.Log(user.Id, 200, new { order = 42 }, DateTime.UtcNow);
```

Production profile shows gen-0 GCs firing every 12 ms under load. The interviewer asks:

1. List every boxing and every implicit allocation in `Log`.
2. Rewrite it to ship zero boxing on the scalars, and explain what still allocates and why it's unavoidable.
3. When is it *correct* to leave boxing in place (i.e., when is chasing zero alloc wrong)?

## Clarifying Questions

- What's the hot-path rate — 10 req/s or 100k req/s? Zero-alloc matters only at scale.
- Is the output format fixed (must be a single string) or can it be structured logging (`{userId}` template)?
- Are we bound to `Console.WriteLine`, or can we hand to a real logger (`ILogger`, Serilog, NLog)?
- What's the target .NET version? `string.Create`, `DefaultInterpolatedStringHandler`, and `ArgumentNullException.ThrowIfNull` behave very differently by TFM.

## Solution

```csharp
public static class HotLogger
{
    public static void Log(int userId, int statusCode, ReadOnlySpan<char> payload, DateTime at)
    {
        Span<char> buf = stackalloc char[128];

        // Interpolated string handler, net 6+ — writes directly into the builder,
        // no boxing of userId/statusCode, no intermediate strings.
        var h = new DefaultInterpolatedStringHandler(0, 4, null, buf);
        h.AppendLiteral("user=");
        h.AppendFormatted(userId);
        h.AppendLiteral(" status=");
        h.AppendFormatted(statusCode);
        h.AppendLiteral(" payload=");
        h.AppendFormatted(payload);
        h.AppendLiteral(" at=");
        h.AppendFormatted(at, "O");

        Console.Out.WriteLine(h.ToStringAndClear());
    }
}
```

For true per-request hot paths, stop building strings altogether — use `ILogger` with a message template:

```csharp
logger.LogInformation(
    "user={UserId} status={StatusCode} payload={Payload} at={At:O}",
    userId, statusCode, payload, at);
```

This defers formatting until a sink actually consumes it — a filtered `Information` level pays only a boxed `object[]`, which pools if you use `LoggerMessage.Define`.

## Walkthrough

Boxing happens whenever a value type is stored where a reference is expected — `object`, an interface variable, or a generic slot whose constraint is reference-shaped.

In the broken version, **every scalar is boxed**:

```text
"user=" + userId          → string.Concat(object, object)
                          → userId is an int, arg is object → BOX #1
" status=" + statusCode   → another BOX #2
" payload=" + payload     → payload is object, already boxed if it was a struct above
" at=" + at.ToString("O") → at.ToString("O") allocates a string; not boxing, but an alloc

Then string.Concat itself allocates the final string + char[] buffer.
Plus the anonymous `new { order = 42 }` at the call site:
  - anonymous class instance on the heap (allocation)
  - ToString() on that object (hidden in string concat) allocates another string
```

`string.Concat(params object?[])` takes `object` — so every `int` / `DateTime` / `bool` gets boxed before the call. That's a 24-byte allocation on 64-bit per box (header + method table + value).

**`DefaultInterpolatedStringHandler`** (since .NET 6) takes a `Span<char>` for the initial buffer and has generic `AppendFormatted<T>(T value)` overloads that accept the concrete type — no boxing, no conversion to `object`. The JIT specialises the handler for each `T` so `int` goes straight to `TryFormat(Span<char>, out int)`.

```text
Before (per call):
  - box userId           (24 B)
  - box statusCode       (24 B)
  - ToString(payload)    (variable, dominant if payload is complex)
  - at.ToString("O")     (~28-byte string)
  - string.Concat builds final message: char[] + string (2 allocations)
  Total per call: 5 objects, ~150+ bytes.

After (with interpolated string handler, stackalloc buffer):
  - handler struct on the stack — zero heap
  - AppendFormatted<int> uses TryFormat into buffer — zero heap
  - final ToStringAndClear() allocates exactly ONE string for the output
  Total per call: 1 object, ~80 bytes.

After (with ILogger + template, below threshold):
  - no formatting at all; check level and return
  Total per call: 0 objects.
```

`Console.WriteLine` itself has a family of overloads — `WriteLine(int)`, `WriteLine(string)`. The broken version forces the `string` overload because that's what `Concat` returns. That's the unavoidable "last allocation" in the fixed version: the output eventually becomes a `string` to hand to `Console.Out.WriteLine(string)`.

You can eliminate even that by calling `Console.Out.Write(ReadOnlySpan<char>)` to write the buffer directly — see Alternatives.

## Tradeoffs

- **Stackalloc buffer** avoids heap for the formatting scratch but constrains the output to a max size. 128 chars is usually enough for structured lines; anything longer (stack traces, JSON) needs `ArrayPool<char>.Shared.Rent`.
- **Interpolated string handler** is a syntactic shift — readers must understand `$""` compiles to a handler chain under the hood. If your team isn't on that mental model yet, code review pushback may outweigh the allocation win.
- **Structured logging with template** is almost always the right real-world answer: it's *also* sink-friendly (JSON shipping, filtering, OpenTelemetry). The handler optimisation matters only when you control the sink and the format is fixed.
- **Zero-alloc is a trap below a threshold.** If the method runs 100 times per second, you saved 15 KB/s of garbage — unmeasurable. Chasing it adds complexity for no gain. Measure first.

## Alternatives

1. **`string.Create<TState>(int length, TState state, SpanAction<char, TState> action)`** — write directly into a new string's backing storage. Eliminates the intermediate buffer; the output string is produced in one allocation. Best when the output length is known up front.
2. **`ArrayPool<char>.Shared.Rent(128)`** instead of `stackalloc` — when the formatted output can exceed stack-safe sizes (~1 KB). Remember to `Return` in a `finally`.
3. **`Utf8Formatter`** + write bytes directly to the stream. Eliminates the `char` → UTF-8 transcode. Appropriate for high-throughput write paths (Kestrel response body, log file writer).
4. **`LoggerMessage.Define<T1, T2, T3>`** — generates a strongly-typed `Action` with per-level-check short circuit, template cached once. The gold standard for ASP.NET logging hot paths.

## Follow-up Questions

- Why does `var x = 5; object o = x;` box, but `List<int>.Add(5)` does not?
- If I call `Console.WriteLine("value: {0}", userId)`, is `userId` boxed?
- Explain why `Dictionary<int, string>` does not box its keys, but using a `struct` key with `Dictionary<IKey, ...>` does.
- What's the cost difference between a gen-0 collection that frees 10k short-lived boxes vs 10k surviving to gen-2?
- Under what circumstances does `DefaultInterpolatedStringHandler` itself allocate?

## Common Mistakes

- "Removing" boxing by switching `object` to `dynamic`. `dynamic` stands on `object` and boxes identically, plus adds DLR overhead.
- Writing `$"user={userId}"` and assuming it doesn't box, then running on .NET Framework / .NET Core 3.1 where `FormattableStringFactory.Create` boxes each argument.
- Assuming `Span<char>` operations are free. `Span` doesn't allocate, but *copies* into it still happen — the win is on the heap, not the CPU.
- Micro-benchmarking with `BenchmarkDotNet` and concluding the zero-alloc version is "faster" when it's only 4 ns faster but 10× harder to read.
- Replacing all `string +` with interpolated strings and assuming the compiler emits handler calls. Older TFMs fall back to `string.Format(object[])` — same boxing, different syntax.
