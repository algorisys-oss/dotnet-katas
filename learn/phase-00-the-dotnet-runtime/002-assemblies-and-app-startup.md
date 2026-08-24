---
id: "phase-00/002-assemblies-and-app-startup"
title: "Assemblies, Loading, and What Startup Time Is Made Of"
phase: 0
sequence: 2
difficulty: "beginner"
tags: ["runtime", "assemblies", "startup"]
prerequisites: ["phase-00/001-from-csharp-to-machine-code"]
estimated_minutes: 10
---

## Concept

An **assembly** is the unit of deployment and of versioning: one `.dll`, containing IL,
metadata, and a manifest listing what it references. The CLR loads assemblies **lazily** —
a referenced DLL is not touched until a type inside it is first needed.

That laziness makes startup a chain of first-touch events:

```
Process start
  → host resolves the runtime (via <app>.runtimeconfig.json)
  → CLR starts, loads System.Private.CoreLib
  → Main's assembly loads
  → JIT compiles Main
  → Main touches a type in another assembly → that DLL loads → its static ctor runs → JIT …
```

Every one of those arrows costs time exactly once. "My API takes 900 ms to serve the first
request and 4 ms after that" is this chain, not a bug.

## Key Insight

> Nothing loads until something asks for it. Startup cost is the sum of every *first* use
> on your startup path — assembly loads, static constructors, and JIT compilation.

## Experiment

```csharp
using System.Reflection;
using System.Runtime.Loader;

AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    Console.WriteLine($"resolving: {name.Name}");
    return null;
};

Console.WriteLine($"loaded at start: {AppDomain.CurrentDomain.GetAssemblies().Length}");

// Nothing from System.Text.Json has been touched yet.
Console.WriteLine("about to serialize");
var json = System.Text.Json.JsonSerializer.Serialize(new { Id = 1, Name = "kata" });
Console.WriteLine(json);

Console.WriteLine($"loaded after:    {AppDomain.CurrentDomain.GetAssemblies().Length}");

foreach (var a in AppDomain.CurrentDomain.GetAssemblies()
             .Select(a => a.GetName().Name!)
             .Where(n => n.StartsWith("System.Text") || n.StartsWith("System.Memory"))
             .Order())
    Console.WriteLine($"  {a}");
```

## Expected Output

```
loaded at start: 7
about to serialize
{"Id":1,"Name":"kata"}
loaded after:    22
  System.Memory
  System.Text.Encoding.Extensions
  System.Text.Encodings.Web
  System.Text.Json
```

The count grows *between* the two prints, and the assemblies listed afterwards are exactly
the ones the serializer needed. `System.Text.Json` and its dependencies were not loaded when
the process started; the serialize call pulled them in. (Absolute counts depend on your
runtime version and what else the program touches — the delta is the point.)

## Challenge

1. Move the serialize call inside `if (args.Length > 99)` so it never executes. Re-run and
   compare the "after" count to the "start" count. They should now match.
2. Add a class with a static constructor that prints. Reference one of its static fields
   halfway through `Main`. Observe that the static constructor runs at that moment, not at
   startup.
3. Publish with `dotnet publish -p:PublishReadyToRun=true` and compare cold startup time.
   Explain which part of the chain R2R removes and which part it does not.

## Deep Dive

Static constructors are the sharpest edge here. The CLR guarantees a type's static
constructor runs exactly once, before the first access to any static member or the first
instance creation — and it does so under a lock. Two consequences bite in production:

- **A static constructor that blocks is a startup stall for everyone**, because every other
  thread touching that type waits on the same type-initialisation lock.
- **A static constructor that throws** wraps the exception in `TypeInitializationException`
  and *poisons the type for the life of the process*. Every later access rethrows the same
  cached exception. This is why a bad connection string in a static field can produce
  thousands of identical, confusing errors from a single root cause.

`AssemblyLoadContext` is the extensibility point underneath all of this. The default
context resolves from the app's `.deps.json`; plugin hosts create their own contexts to
load a DLL — and its private dependency versions — in isolation, and to unload it later.

## Common Mistakes

- **Doing I/O in a static constructor.** It runs under a lock, on whichever thread happened
  to arrive first, and its exceptions are cached forever. Use explicit initialisation or DI.
- **Assuming a reference means a load.** Referencing an assembly at compile time costs
  nothing at runtime until a type in it is used.
- **Blaming the framework for cold-start latency.** Hit the endpoint twice. If the second
  call is fast, you are measuring first-touch cost, and the fix is R2R, AOT, or warmup —
  not micro-optimising your handler.
