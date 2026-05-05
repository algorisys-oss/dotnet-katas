---
id: core/008-extension-method-resolution
title: "Predict which method gets called when an instance method and an extension method share a name"
topic: core
subtopic: language
difficulty: mid
companies: []
tags: [extension-method, static, resolution, nullable]
estimated_minutes: 15
---

## Problem

```csharp
public class Greeter
{
    public string Hello() => "instance";
}

public static class GreeterExtensions
{
    public static string Hello(this Greeter g) => "extension";
}

new Greeter().Hello();   // ?

string? s = null;
s.Length;                 // throws NullReferenceException
s.LengthOrZero();         // does NOT throw — why?
```

Three things to answer:

1. Which `Hello()` runs at the call site?
2. Why does the extension method on `null` not throw?
3. How do you force the extension method to win when both exist?

## Clarifying Questions

- Are both methods in scope (same `using` namespace)?
- Is the instance method declared in a base class or the same class?
- What's the `this` parameter's nullability — `T`, `T?`, `T : class`, `T : struct`?
- Do we control both sides of the call (both definitions), or is one of them in a third-party library?

## Solution

```csharp
// 1. Instance method always wins when accessible and applicable.
new Greeter().Hello();   // "instance"

// 2. Force the extension via static-call form.
GreeterExtensions.Hello(new Greeter());   // "extension"

// 3. Null-safe extension — `this` is just a parameter; nothing dereferences it
//    until the body does, and the body checks first.
public static int LengthOrZero(this string? s) => s?.Length ?? 0;

string? s = null;
s.LengthOrZero();   // 0
```

## Walkthrough

Extension methods are pure compiler sugar over a static method call. The line:

```csharp
greeter.Hello()
```

…goes through method resolution in this order (simplified):

```text
1. Look for an instance method `Hello()` on Greeter or its base classes.
2. If found and applicable (matching arg types) → bind to it. STOP.
3. Otherwise, look for static methods marked `[Extension]` whose first parameter
   is `this Greeter` (or a base type), in the imported namespaces. Bind.
4. Otherwise, compile error.
```

So the answer to (1) is "instance always wins" — the compiler doesn't even consider the extension when an instance method is applicable. This is intentional: a third-party library cannot break your code by adding an extension method that collides with one of your instance methods.

For (2), look at the IL of the call site:

```text
    ldnull
    call int Solution.GreeterExtensions::LengthOrZero(string)
```

That's a `call`, not `callvirt`. There is no `this` dereference — the `null` value is passed as an ordinary argument to a static method. The body of `LengthOrZero` is responsible for handling it:

```csharp
public static int LengthOrZero(this string? s) => s?.Length ?? 0;
```

The `?.` here is what prevents NRE. Drop it and the extension would throw — but on the line `s.Length`, *inside* the extension, not at the call site.

By contrast, instance method calls compile to `callvirt` (or `call` for non-virtual on value types), which performs a null check on `this` before transferring control:

```text
    ldnull
    callvirt instance string Greeter::Hello()  ← throws here on null
```

For (3), the workaround is the explicit static-call syntax: `GreeterExtensions.Hello(g)`. This bypasses the resolution rule entirely because there's no instance dispatch in play.

**Generic extension methods** are inferred at the call site. `42.Tagged("answer")` works because the compiler infers `T = int` from the receiver. `(null as string).Tagged("x")` requires an explicit cast because `null` has no inferable type.

## Tradeoffs

- **Extension methods compose well with LINQ-style fluent APIs** — `source.Where(p).Select(s).First()` is three extensions on `IEnumerable<T>`. They feel like instance methods to readers.
- **Discoverability suffers.** IntelliSense shows extensions only when their namespace is imported. New team members may not realise the methods exist.
- **You can't override an extension** — you can only shadow it by adding an instance method (which then takes priority).
- **Versioning** is a real risk. If a library adds an instance method with a name matching a popular extension method, every consumer's call site silently changes binding without a build error.
- **Null-safe extensions are sometimes a footgun.** They look like instance method calls in source but don't behave like them. Reviewers reading `customer.IsValid()` may not realise it returns `false` for `null`.

## Alternatives

1. **Static helper class with explicit calls** — `StringHelpers.LengthOrZero(s)`. Loses fluency, gains explicitness. Easier to refactor and grep for.
2. **Instance method on a wrapper type** — wrap `string?` in `Maybe<string>` and put real instance methods on `Maybe`. Heavier, but null-handling is part of the type, not a hidden extension behaviour.
3. **C# 8 default interface methods (DIM)** — gives interface-level "extension" behaviour with proper override semantics. Only works when the receiver is the interface type and you control the interface.
4. **Source generators** — generate per-type wrappers without the runtime cost of reflection or dynamic dispatch.

## Follow-up Questions

- Why does `(null as Greeter).Hello()` compile but throw, while the same call on a `null` extension target compiles and does not?
- What happens when *two* extension methods with the same signature are in scope (different namespaces)?
- How does the compiler resolve `IEnumerable<int>.Where(...)` vs an extension `Where` you wrote yourself on `List<int>`?
- Why must extension methods be in a `static` class with `static` methods marked with `this` on the first parameter?
- Can extension methods be `async`? `ref`? `in`? What constraints apply?

## Common Mistakes

- Assuming an extension can "override" a base-class virtual instance method. It cannot — instance always wins.
- Calling an extension method on `null` and then dereferencing `this` inside without a null check. The exception location is misleading.
- Importing the wrong namespace and getting a different overload than expected. Common with `System.Linq` vs Entity Framework's `Microsoft.EntityFrameworkCore` extensions on `IQueryable`.
- Defining an extension method on `object` and accidentally shadowing it with `IEnumerable.Where`-style ambiguity. Compiler errors are unhelpful here.
- Writing `s?.Hello()` where `Hello` is an extension and expecting null-safe behaviour. The `?.` short-circuits before the extension is called, so extension-side null handling never runs.
