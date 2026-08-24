---
id: "phase-02/001-virtual-and-interface-dispatch"
title: "How a Virtual Call Finds Its Method"
phase: 2
sequence: 1
difficulty: "intermediate"
tags: ["oop", "dispatch", "vtable", "interfaces"]
prerequisites: ["phase-01/001-value-and-reference-types"]
estimated_minutes: 12
---

## Concept

Every reference-type object starts with two hidden words: a sync block index and a
**method table pointer**. The method table is the type's identity at runtime — it is what
`GetType()` returns, what a cast checks, and what a virtual call reads.

Three dispatch mechanisms, in ascending cost:

- **Non-virtual call** (`call`): the target is baked into the instruction. Zero indirection,
  and the JIT can inline it.
- **Virtual call** (`callvirt` on a virtual method): load the object's method table pointer,
  index a fixed slot, jump. One indirection, and it also serves as the null check.
- **Interface call**: the interface's slot is not at a fixed offset — a class may implement
  many interfaces in any order — so the runtime uses a per-call-site **stub** that caches
  the last resolved target and falls back to a lookup on a miss.

`sealed` matters because it lets the JIT prove there is no override and **devirtualise** —
turning a virtual call back into a direct call it can then inline.

## Key Insight

> `callvirt` is emitted even for non-virtual instance methods, because it null-checks for
> free. What makes a call *virtual* is whether the method is `virtual`, not the opcode.

:::visual virtual-dispatch

## Experiment

```csharp
Base b = new Derived();
IShape i = b;

Console.WriteLine(b.Area());                   // virtual → Derived.Area
Console.WriteLine(i.Area());                   // interface → Derived.Area
Console.WriteLine(b.GetType().Name);           // method table identity

// Hiding is NOT overriding — resolved from the static type.
Console.WriteLine(Describe(new Cat()));
Console.WriteLine(((Animal)new Cat()).Speak());

static string Describe(Animal a) => a.Speak();

interface IShape { double Area(); }

class Base : IShape
{
    public virtual double Area() => 1;
    public double Name() => 2;                 // non-virtual
}

sealed class Derived : Base
{
    public override double Area() => 3;
}

class Animal { public string Speak() => "..."; }              // not virtual
class Cat : Animal { public new string Speak() => "meow"; }   // hides, does not override
```

## Expected Output

```
3
3
Derived
...
...
```

Both virtual and interface calls land on `Derived.Area`. But `Describe` prints `...`,
because `Speak` is not virtual — `new` created a *second, unrelated* method and the
compiler picked the one matching the parameter's declared type. Only the object's method
table can override; hiding is a compile-time trick.

## Challenge

1. Remove `sealed` from `Derived`, add a `Sealed2 : Derived` that overrides nothing, and
   reason about which calls the JIT can still devirtualise.
2. Change `Animal.Speak` to `virtual` and `Cat.Speak` to `override`. Which line of output
   changes? Why only that one?
3. Implement `IShape` **explicitly** (`double IShape.Area() => 4;`). Which of `b.Area()`
   and `i.Area()` changes, and what does that tell you about where explicit implementations
   live?

## Deep Dive

Interface dispatch in CoreCLR uses **virtual stub dispatch**. Each call site starts at a
generic resolver; on the first call it resolves the target and rewrites itself into a
*monomorphic* stub — "if the method table is X, jump straight to Y." A site that only ever
sees one implementing type is therefore nearly as cheap as a virtual call. A site that sees
many types thrashes the stub and degrades to a hash lookup. This is why an interface used
polymorphically in a hot loop can measure noticeably slower than the same code with one
concrete type, and why "extract an interface for testability" is occasionally a real
micro-cost in the tightest paths — and almost never one worth worrying about elsewhere.

Devirtualisation is the JIT's biggest lever here. It applies when the type is `sealed`, when
the method is `sealed override`, when the JIT can see the exact allocation
(`new Derived().Area()`), or via **guarded devirtualisation**, where tier-1 uses profile
data to emit "if type == Derived, inlined body; else virtual call."

## Common Mistakes

- **Using `new` to hide when you meant `override`.** The compiler warns without `new`; adding
  `new` silences the warning and keeps the bug.
- **Calling a virtual method from a constructor.** The derived override runs before the
  derived constructor body, so it sees uninitialised fields.
- **Believing an interface call costs the same as a virtual one.** It usually does, right
  up until the call site becomes polymorphic.
