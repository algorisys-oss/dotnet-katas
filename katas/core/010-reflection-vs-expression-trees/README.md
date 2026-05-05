---
id: core/010-reflection-vs-expression-trees
title: "Same dynamic property access — reflection, expression trees, source generators. Pick one and explain"
topic: core
subtopic: reflection
difficulty: mid
companies: []
tags: [reflection, expression-tree, source-generator, performance]
estimated_minutes: 25
---

## Problem

You're writing a generic CSV exporter that takes any `T` and a list of property names. For each row, you read each named property and write its `ToString()`.

```csharp
foreach (var row in items)
    foreach (var name in propertyNames)
        writer.Write(GetProp(row, name));
```

Three implementations of `GetProp`:

```csharp
// A: Reflection
prop.GetValue(target);

// B: Expression tree compiled once
Expression.Lambda<Func<T,object>>(...).Compile();

// C: Source-generated strongly-typed accessor at build time
TypeAccessors.For<Customer>().Get(target, name);
```

Pick one. Explain the runtime cost difference, the developer ergonomics, and when each one wins.

## Clarifying Questions

- How hot is this — 100 rows/sec or 100k? Different cost-curve regimes.
- Do we need `set` as well, or only `get`?
- Are property names known at compile time, or are they runtime input (e.g. user-supplied)?
- Is AOT a target? AOT bans `Expression.Compile`.
- Do we control the type, or is it third-party?

## Solution

Cache compiled delegates per `(T, propertyName)`:

```csharp
public static class GetterCache<T>
{
    private static readonly Dictionary<string, Func<T, object?>> _cache = new();
    private static readonly Lock _gate = new();

    public static Func<T, object?> Get(string name)
    {
        lock (_gate)
        {
            if (!_cache.TryGetValue(name, out var fn))
            {
                fn = CompileGetter<T>(name);
                _cache[name] = fn;
            }
            return fn;
        }
    }
}

public static Func<T, object?> CompileGetter<T>(string propertyName)
{
    var instance = Expression.Parameter(typeof(T), "x");
    var prop = Expression.Property(instance, propertyName);
    var box = Expression.Convert(prop, typeof(object));
    return Expression.Lambda<Func<T, object?>>(box, instance).Compile();
}
```

Compile cost is paid once per `(T, name)`. After that, the delegate runs at near-direct-call speed.

## Walkthrough

The three approaches sit on a curve from "easy and slow" to "hard and fast":

```text
                ergonomics  →
   reflection  *
                       *  expression tree (cached)
                                       *  source generator
                                                ←  performance
```

**Reflection.** `target.GetType().GetProperty("Name").GetValue(target)` runs through several runtime checks: type lookup, property lookup (linear scan or dictionary, depending on `BindingFlags`), security demand, then a virtual `MethodInfo.Invoke` that boxes the result. Per-call cost is hundreds of nanoseconds. Allocations: `MethodInfo[]` for the GetMethod, a boxing allocation for value types.

**Expression trees.** You build an AST that *describes* the access, then call `Compile()`. The AST:

```text
Lambda
  Parameter: x : T
  Body:
    Convert(to: object,
      Property(name: "Id",
        target: x))
```

`Compile()` JIT-emits IL equivalent to `(T x) => (object)x.Id`. After compile, calling the resulting `Func<T, object?>` is two virtual calls (delegate invoke + property getter) plus one box for value types. Per-call cost: low tens of nanoseconds. Per-compile cost: ~ms range, allocating ~100 KB for the expression tree, IL emit, and JIT-compiled stub.

So the expression-tree approach is only a win when the compiled delegate gets reused. If you compile per call, you've made things *worse* than reflection. The cache above is mandatory.

**Source generator.** A Roslyn analyser runs at build time, sees `[GenerateAccessors] partial class Customer`, and emits source like:

```csharp
public partial class Customer
{
    public static class Accessors
    {
        public static object? Get(Customer x, string name) => name switch
        {
            "Id" => x.Id,
            "Name" => x.Name,
            "Created" => x.Created,
            _ => throw new ArgumentException(name)
        };
    }
}
```

You ship that source in your assembly. Per-call cost: a switch on string (hash-table lookup, ~1ns) plus the property access. No boxing for value types if the generator emits typed paths. No JIT compilation at runtime. AOT-compatible.

```text
Per-call cost (x86_64, .NET 9):
  Reflection                  ~250 ns
  Expression (cached)          ~25 ns
  Source-gen (compiled in)     ~5 ns
  Direct call (oracle)          ~2 ns
```

Compile cost amortisation:

```text
                Compile        Steady     Break-even vs reflection
                cost           cost
  Reflection    0              250 ns     —
  Expression   ~1ms = 1M ns    25 ns      ~4500 calls
  Source-gen   build-time      5 ns       1 call (the build cost is shared)
```

**When to pick what.**

- **Reflection** — you don't care about hot-path perf, the property names are highly dynamic, code is one-off. Admin tools, debug dumpers, configuration loaders.
- **Expression trees** — names are runtime-discovered but the *set* is bounded; you'll call each compiled delegate thousands of times. ORMs, serialisers, AutoMapper, Dapper, EF Core.
- **Source generator** — properties are known at compile time and perf matters. AOT scenarios. Modern serialisers (`System.Text.Json` source gen, Mapperly, MediatR source-gen). Best ergonomics for the consumer; harder to author.

## Tradeoffs

- **AOT incompatibility of `Expression.Compile`.** It calls `RuntimeMethodHandle.GetFunctionPointer`, which trimming/AOT bans by default. Source generators are the AOT-safe path.
- **Reflection allocations.** `GetProperty(name)` allocates a string lookup; `GetValue` boxes value types. Both compound under load.
- **Expression compile is not free.** The expression tree object graph and JIT machinery cost real RAM. Compile per-app, not per-request.
- **Source-gen developer experience.** Build-time errors are surfaced through analyzer output; debugging the generator is awkward (`dotnet build /p:EmitCompilerGeneratedFiles=true` to see emitted source).
- **Caching expression trees needs careful keying.** `(typeof(T), name)` is the natural key. Avoid string keys that could collide across types.

## Alternatives

1. **`DynamicMethod` + `ILGenerator`** — emit IL by hand. Slightly faster compile than expression trees, but you write IL. Niche.
2. **`FastMember`** (NuGet) — packaged expression-tree caching for accessors. Mature, used by Dapper.
3. **`Reflection.Emit` for set-once builders** — when you need both get and set with maximum control. Required for some serialisers.
4. **`MethodInfo.CreateDelegate<T>()`** — turn a `MethodInfo` into a typed delegate without expression trees. Good middle ground for reflection-heavy code that has the `MethodInfo` cached.

## Follow-up Questions

- What does `Expression.Compile()` actually emit, in IL terms? How is it different from JIT-compiled C#?
- For value-type properties, where does the boxing happen — in the expression tree or the call site?
- Why does `Expression.Compile()` fail under AOT? What does `Expression.Lambda<T>(...).CompileToMethod` do differently?
- How would you implement a *setter* version? What's the difference for `init`-only properties?
- Can a source generator emit code that uses unsafe pointers to access fields directly? When would that be appropriate?

## Common Mistakes

- Calling `Expression.Compile` per request — turns a fast path into a slow path.
- Using reflection inside a tight loop because it "looks fine" — measure.
- Caching keyed by `propertyName` only, ignoring the type. Two `T`s with same property name share a delegate that crashes when invoked.
- Assuming source generators are always faster — for one-off operations, the build-time cost can dwarf the savings.
- Falling back to reflection in AOT scenarios without knowing it'll throw at runtime. Test under PublishAot.
