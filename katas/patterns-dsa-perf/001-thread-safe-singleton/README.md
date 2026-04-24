---
id: patterns-dsa-perf/001-thread-safe-singleton
title: "Implement a thread-safe singleton in C# — five ways, rank them"
topic: patterns-dsa-perf
subtopic: patterns
difficulty: mid
companies: [TCS, Infosys, Microsoft, Wipro]
tags: [singleton, thread-safety, lazy, double-check, patterns]
estimated_minutes: 25
---

## Problem

The classic Indian-interview warmup. You're asked to implement `Singleton` with a thread-safe `Instance` accessor, then to list every way you know, then to defend the one you'd ship.

1. Implement 5 thread-safe singleton variants. Rank them by readability and perf.
2. What does the CLR give you for free that makes one variant a one-liner?
3. Why would you ever *not* use a singleton in a modern .NET codebase?
4. What's wrong with the double-checked locking pattern on pre-.NET 2 CLRs? Why is it safe on modern ones?

## Clarifying Questions

- Is the constructor expensive? If trivial, the fastest variants are all fine. If it touches IO or takes seconds, laziness matters.
- Do we need to support resetting the singleton in tests? (Most "pure" singletons can't be reset, which is the main reason the pattern gets replaced by DI.)
- Is this a one-off class, or is the team using DI? (If DI, use `AddSingleton<T>()` and move on.)
- Does the type need a destructor / `IDisposable`? Singletons and `IDisposable` don't play well.

## Solution

```csharp
// 1. Static readonly field + private constructor. Simplest. CLR guarantees thread-safe
//    type initialization exactly once. This is what you should ship almost always.
public sealed class V1_Static
{
    public static readonly V1_Static Instance = new V1_Static();
    private V1_Static() { }
}

// 2. Static constructor + readonly field. Identical guarantees, gives you a place
//    to put initialization logic that's separate from the field initializer.
public sealed class V2_StaticCtor
{
    public static readonly V2_StaticCtor Instance;
    static V2_StaticCtor() { Instance = new V2_StaticCtor(); }
    private V2_StaticCtor() { }
}

// 3. Lazy<T> — laziness with BeforeFieldInit-safe semantics. Default mode is
//    LazyThreadSafetyMode.ExecutionAndPublication: thread-safe, one execution wins.
public sealed class V3_Lazy
{
    private static readonly Lazy<V3_Lazy> _lazy = new(() => new V3_Lazy());
    public static V3_Lazy Instance => _lazy.Value;
    private V3_Lazy() { }
}

// 4. Double-checked locking with volatile — legacy pattern, mostly historical on .NET.
public sealed class V4_DoubleCheck
{
    private static volatile V4_DoubleCheck? _instance;
    private static readonly object _gate = new();
    public static V4_DoubleCheck Instance
    {
        get
        {
            if (_instance is null)
            {
                lock (_gate)
                {
                    if (_instance is null) _instance = new V4_DoubleCheck();
                }
            }
            return _instance;
        }
    }
    private V4_DoubleCheck() { }
}

// 5. Eager-init via generic holder. "Lazy through type system" — the nested class
//    is only initialized when someone accesses .Instance.
public sealed class V5_NestedHolder
{
    public static V5_NestedHolder Instance => Holder.Value;
    private V5_NestedHolder() { }
    private static class Holder
    {
        internal static readonly V5_NestedHolder Value = new V5_NestedHolder();
    }
}
```

**Ranked.** `V1` for 90% of cases. `V3` when you want explicit laziness. `V5` when you want laziness without `Lazy<T>`'s struct overhead. `V2` when the ctor needs multi-line logic. `V4` only as an interview-answer to show you know what came before `Lazy<T>`.

## Walkthrough

The CLR runs a type initializer (static constructor or static field initializer) exactly once, ever, per type per AppDomain, and it blocks every other thread trying to use the type until it finishes. That's `beforefieldinit` semantics with one wrinkle: if you declare a `static` constructor explicitly, initialization is deferred until "just before first use of any member". Without an explicit `static` ctor, the CLR may init eagerly as an optimisation.

**V1 is the simplest** because `static readonly V1 Instance = new V1();` is a field initializer — the CLR guarantees exactly-once execution, thread-safe, atomic publication. No locks, no volatile, no double-check, no `Lazy<T>`. One line.

```text
CLR type initialization (simplified):

Thread A: touches V1.Instance for the first time
  ┌─ CLR type-init lock on V1 acquired
  │   run static field initializers:
  │     Instance = new V1()
  │   mark V1 initialized
  └─ release lock

Thread B: touches V1.Instance concurrently
  ┌─ CLR type-init lock on V1: blocks until A finishes
  │   sees initialized state → returns Instance
  └─ release lock
```

**V4's historical importance.** Pre-Java-5 and pre-ECMA-335-2.0, the memory model did not guarantee that a non-null `_instance` you saw meant its constructor had *completed* — you could get a reference to a partially-initialized object. `volatile` + double-check fixed it by erecting memory fences. On modern .NET (ECMA-335 §12.6.6 on locks; CLR 2.0+), a non-volatile write inside a `lock` is safe without `volatile`, but most implementations keep `volatile` anyway as belt-and-braces.

**V3 with `Lazy<T>`.** `LazyThreadSafetyMode.ExecutionAndPublication` (the default) means: the factory delegate runs at most once; other threads block until it finishes; the result is published with release-semantics. `PublicationOnly` allows multiple executions but still publishes the first result atomically. `None` is single-threaded — a bug waiting to happen.

**Why V1 beats V4 on perf.** V1 has a single unconditional load after class initialization. V4 has an extra null-check before the method call, and under race the `lock` adds ~30 ns on the first call. The cost compounds because V4's pattern tempts you to write it for every singleton, at every call site.

**DI makes all of this academic.** If the type is a singleton because "there should only be one", register it with the DI container (`services.AddSingleton<IFoo, Foo>()`). The container gives you testability (replace with a fake), construction logic (constructor injection), and disposability (container disposes on shutdown). The `Instance` property pattern is appropriate only when there's no DI container around — in small console apps, library entry points, or tight embedded scenarios.

## Tradeoffs

- **V1** — minimal, fast, eager (may init earlier than strictly needed). Ship this by default.
- **V3** — explicit laziness. Slight overhead (the `Lazy<T>` wrapper). Useful when the ctor is expensive and you genuinely don't want it running at class-load time.
- **V5** — nested-class trick. Same laziness as V3 without the wrapper allocation. Less idiomatic; people read it twice.
- **V4** — pedagogy only. Don't ship.
- **DI-registered singleton** — recommended for anything beyond a utility. Testability is the win.

## Alternatives

1. **`System.Threading.LazyInitializer.EnsureInitialized<T>`** — for lazy-init of a field without a wrapper object. Useful inside larger classes, not as a singleton pattern.
2. **Monostate pattern** — no instance, all static state. Fine for pure utility types. Tests can't isolate; don't use for anything with state.
3. **Dependency-injected scoped/transient** — if "only one should exist per scope", use Scoped, not singleton. The bug you're often trying to fix is "why do I need to share this globally?"
4. **Module initializer (.NET 5+)** — `[ModuleInitializer]` method runs once per module load. Rare, but useful for registering type converters / logging on app start.

## Follow-up Questions

- If `V1.Instance` is accessed from a static constructor of another type that is itself being initialized, what happens? (Hint: CLR init graphs can deadlock; show why.)
- Explain what `beforefieldinit` changes. When does it matter for observable behaviour?
- Show a singleton that must throw a specific exception if the constructor fails. Which variant suits it? (V2 — explicit static ctor can re-throw the `TypeInitializationException` wrapper.)
- Why does a singleton with `IDisposable` rarely make sense?
- How would you reset a singleton for testing without using DI? (Answer: you shouldn't — but reflection + `RuntimeHelpers.RunClassConstructor` is how people do it.)

## Common Mistakes

- Using `static` for a type that actually needs instance state — you've invented a singleton without the name, and it's not testable.
- Writing `V4` from muscle memory when `V1` would do.
- Adding `[ThreadStatic]` to singletons "for safety". `[ThreadStatic]` gives you one instance per thread — exactly the opposite of a singleton.
- Exposing a singleton in a library. Your library users can't fake it in tests.
- Making the singleton mutable. Now every concurrent read/write needs its own synchronisation, and the "singleton" part of the pattern gave you nothing.
