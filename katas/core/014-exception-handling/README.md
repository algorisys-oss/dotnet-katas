---
id: core/014-exception-handling
title: "Will finally always run? Why is `throw ex` a bug? Build a custom exception"
topic: core
subtopic: exceptions
difficulty: junior
companies: []
tags: [exception, try-catch, finally, custom-exception, rethrow]
estimated_minutes: 15
---

## Problem

Three common Beginner / Junior interview questions in one kata:

1. **What does try / catch / finally do? Will `finally` always run?**
2. **Why is `throw ex;` a bad practice? What should you do instead?**
3. **How do you create a custom exception, and when is it useful?**

Build a `FundsTransfer` class that demonstrates all three. Show four ways to handle/rethrow an exception and explain when each is right.

## Clarifying Questions

- Should the custom exception carry domain data (amounts, account IDs)? Yes — that's why custom exceptions exist.
- Do we need to preserve the original cause when rethrowing? Almost always yes.
- Should we throw or return a result for "expected" failures like overdraw? Depends — discussed below.
- Are exception filters (`catch (X) when (...)`) on syllabus? Yes, .NET 6+ standard.

## Solution

```csharp
public class InsufficientBalanceException : Exception
{
    public decimal RequestedAmount { get; }
    public decimal AvailableBalance { get; }
    public InsufficientBalanceException(decimal requested, decimal available)
        : base($"Cannot withdraw {requested}; only {available} available")
    {
        RequestedAmount = requested;
        AvailableBalance = available;
    }
}

public void Transfer(decimal amount)
{
    try
    {
        if (amount <= 0) throw new ArgumentException("Amount must be positive");
        if (amount > SourceBalance)
            throw new InsufficientBalanceException(amount, SourceBalance);

        SourceBalance -= amount;
        DestBalance += amount;
    }
    finally
    {
        ResourceClosed = true;       // runs even if the try threw
    }
}
```

The four rethrow patterns:

```csharp
// 1. WRONG — resets the stack trace to this catch line.
catch (Exception ex) { throw ex; }

// 2. RIGHT — preserves the original stack trace.
catch (Exception) { /* log */ throw; }

// 3. WRAP — replace with a higher-level exception, but keep the cause.
catch (Exception ex) { throw new InvalidOperationException("Transfer failed", ex); }

// 4. FILTER — only catch when a condition holds.
catch (InsufficientBalanceException ex) when (ex.RequestedAmount > 1_00_000) { ... }
```

## Walkthrough

### `try / catch / finally` — what runs and when

```text
try
{
    risky();          // (a) runs first
}
catch (FooEx ex)
{
    handleFoo();      // (b) runs ONLY if risky() threw FooEx
}
catch (Exception ex)
{
    handleAny();      // (c) runs for any other exception
}
finally
{
    cleanup();        // (d) ALWAYS runs — exceptions or not
}
```

`finally` runs:

- ✅ When `try` finishes normally.
- ✅ When `try` throws and a `catch` handles it.
- ✅ When `try` throws and **no** `catch` handles it (the exception still propagates after `finally` runs).
- ✅ When `try` does `return` early — `finally` still runs before the function exits.

`finally` does **not** run in three rare cases: process kill (`Environment.FailFast`, `kill -9`), stack overflow, or a corrupted-state exception in older .NET Framework. For 99% of code, treat `finally` as guaranteed.

That's why `using` blocks (which compile to `try/finally`) reliably dispose resources even when exceptions fly.

### Why `throw ex;` is a bug

When you write `catch (Exception ex) { throw ex; }`, the runtime treats this as throwing a *new* exception originating at this line. The original stack trace gets discarded. So the bug looks like it happened in your catch block, not where it actually happened.

```text
WITH `throw ex;`:
  System.InvalidOperationException: original
    at MyService.HandlerThatRethrows(...)         ← this is the catch block
                                                   ← original location LOST

WITH `throw;`:
  System.InvalidOperationException: original
    at PaymentGateway.Charge(...)                 ← real failure point ✓
    at OrderService.Place(...)
    at MyService.HandlerThatRethrows(...)
```

Bare `throw;` rethrows the *same* exception with the original stack intact. Always prefer it. The only time you should use `throw new XxxException(...)` is when you're deliberately wrapping with a higher-level exception (and you should pass the original as the inner exception to preserve the cause).

### Custom exceptions — when worth the trouble

Use a custom exception when:

- You want callers to **catch this specific failure** without grabbing unrelated `InvalidOperationException`s.
- You want to **carry structured data** (amounts, IDs, validation errors) on the exception object.
- The failure represents a **domain concept** (insufficient balance, fraud limit hit, KYC pending) that deserves a name.

Don't create a custom exception when:

- The standard one fits — `ArgumentException`, `ArgumentNullException`, `InvalidOperationException`, `NotSupportedException`, `KeyNotFoundException`.
- The condition is *expected* and not exceptional. For "did the user enter a valid amount?", return a `Result` or `bool`, don't throw — exceptions are for *unexpected* situations and have measurable cost (~5–50µs each).

### Exception filters — `catch (X) when (predicate)`

```csharp
catch (InsufficientBalanceException ex) when (ex.RequestedAmount > 1_00_000) { ... }
catch (InsufficientBalanceException) { ... }   // smaller amounts go here
```

Filters run *before* the catch block. If the predicate returns false, the catch is skipped and the exception keeps propagating to the next handler. This is more efficient than catching, checking, and rethrowing — because the stack hasn't been unwound yet, debuggers can still inspect the original throw site.

### Exception cost — measure before adopting "throw for control flow"

Throwing in .NET has real cost. On the broken-fast-path (no debugger attached, JIT'd):

- Allocating + throwing + catching: ~5–50 µs depending on stack depth.
- Building the stack trace string: another 10–100 µs (lazy, only on `.ToString()`).

That's fine for genuine errors. It's a problem if you throw on every other request as a control-flow tool. The standard rule: **exceptional flow → exception; expected flow → return value**.

## Tradeoffs

- **`finally` is your cleanup safety net.** Use it (or `using`) for files, DB connections, locks. Don't put cleanup *only* in the success path.
- **`throw;` is almost always the rethrow you want.** Reserve `throw new ...(ex)` for genuine wrap-with-higher-level patterns.
- **Custom exceptions cost very little to define.** Worth it whenever a category of failure has a clear name and structured data.
- **Filters help observability.** They preserve the call stack, which is invaluable in production logs.
- **Don't catch `Exception` at random points.** Catch what you can handle; let the rest bubble up to a top-level handler that logs and returns 500.

## Alternatives

1. **Result types** — `Result<T, Error>`, `OneOf<Success, Failure>`. Errors as values, no throw. Functional style; common in F# / Rust influences.
2. **Try-pattern** — `bool TryParse(string s, out int value)` — return false instead of throwing for "expected miss" cases. Idiomatic in BCL.
3. **Global exception handler middleware** in ASP.NET Core (`UseExceptionHandler`) — catch unhandled exceptions at the request boundary and return JSON-shaped errors.
4. **Polly retry / circuit breaker policies** — for transient failures (HTTP timeouts, DB deadlocks), wrap the call in a Polly policy that retries with backoff.

## Follow-up Questions

- What's the difference between `Exception.Message` and `Exception.ToString()`? Which one should you log?
- How do you write your own exception that survives JSON serialisation across a Web API boundary?
- A `try { } finally { return 5; }` — what happens if the try also returns? What if it throws? (CS0162-ish — finally's return swallows everything; the compiler warns.)
- What's the difference between `ArgumentException` and `ArgumentNullException`?
- When should you use `[Serializable]` on a custom exception? (Pre-.NET 5: yes for cross-AppDomain. Post-.NET 5: rarely matters.)

## Common Mistakes

- `throw ex;` instead of `throw;` — kills the stack trace.
- Empty `catch (Exception) { }` — silences errors so production breaks invisibly.
- Throwing exceptions for routine validation (e.g., user typed wrong password) — slow and noisy in logs.
- Catching the wrong exception type — `catch (Exception)` when you only know how to handle one specific type.
- Forgetting that `finally` runs after `return` inside `try` — easy to get cleanup ordering wrong.
- Custom exceptions inheriting from `ApplicationException` — that's a deprecated pattern. Inherit from `Exception` directly.
