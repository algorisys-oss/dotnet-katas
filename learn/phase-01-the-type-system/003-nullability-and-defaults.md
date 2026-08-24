---
id: "phase-01/003-nullability-and-defaults"
title: "Nullable Reference Types Are a Lie the Compiler Tells You"
phase: 1
sequence: 3
difficulty: "intermediate"
tags: ["nullability", "default", "generics"]
prerequisites: ["phase-01/002-boxing-and-equality"]
estimated_minutes: 11
---

## Concept

There are two completely different nullability features in C# and they share a syntax.

`int?` is **`Nullable<int>`** — a real struct with a `HasValue` flag and a `Value` field. It
exists at runtime, it changes the layout of your data, and it is enforced.

`string?` is **a compile-time annotation**. It emits a `[Nullable]` attribute in metadata
and changes nothing about the generated code. At runtime `string?` and `string` are the
identical type. Every null check the compiler nags you about is advisory; nothing stops a
null from arriving via reflection, deserialization, a library compiled without the feature,
or a plain `null!`.

`default(T)` is the third piece: it is `null` for reference types and the all-zeros value
for value types — which is why a generic method cannot simply return `null`.

## Key Insight

> `int?` is a type. `string?` is a warning. The first survives to runtime; the second is
> erased.

## Experiment

```csharp
#nullable enable
using System.Reflection;

// `string?` and `string` are the SAME runtime type — the annotation is erased.
var maybeField = typeof(Box).GetField(nameof(Box.Maybe))!.FieldType;
var neverField = typeof(Box).GetField(nameof(Box.Never))!.FieldType;
Console.WriteLine(maybeField == neverField);

// `int?` is Nullable<int> — a genuinely different type that survives to runtime.
Console.WriteLine(typeof(int?) == typeof(int));
Console.WriteLine(Nullable.GetUnderlyingType(typeof(int?))!.Name);

string? maybe = null;
string  never = maybe!;                                    // ! silences the compiler only
Console.WriteLine(never is null);                          // ...and it really is null

static T? FirstOrDefault<T>(IEnumerable<T> src)
{
    foreach (var item in src) return item;
    return default;                                        // null for classes, 0 for ints
}

Console.WriteLine($"empty ints:    {FirstOrDefault(Array.Empty<int>())}");
Console.WriteLine($"empty strings: {FirstOrDefault(Array.Empty<string>()) ?? "<null>"}");

int? a = null, b = 0;
Console.WriteLine($"a == b:            {a == b}");
Console.WriteLine($"a > b:             {a > b}");
Console.WriteLine($"a <= b:            {a <= b}");
Console.WriteLine($"!(a > b):          {!(a > b)}");

class Box { public string? Maybe; public string Never = ""; }
```

## Expected Output

```
True
False
Int32
True
empty ints:    0
empty strings: <null>
a == b:            False
a > b:             False
a <= b:            False
!(a > b):          True
```

The first three lines are the whole distinction: two differently-annotated `string` fields
report the *same* `FieldType`, while `typeof(int?)` is not `typeof(int)` at all — it is
`Nullable<int>`, a separate type the runtime knows about, whose underlying type is `Int32`.

Now look at the last three lines. `a > b` is false *and* `a <= b` is false, because comparison
operators on nullables return false whenever either operand is null. Ordinary trichotomy —
exactly one of `<`, `==`, `>` holds — does not apply, so `!(a > b)` is not the same as
`a <= b`. This is a genuine source of production bugs in pricing and threshold logic.

## Challenge

1. Write `record User(int Id, string Name);` and deserialize `{"Id":1}` into it with
   `System.Text.Json`. `Name` is non-nullable. Is it null at runtime? What does that tell
   you about how much the annotation protects you?
2. Write `static T Max<T>(T a, T b)` for any `T`. What constraint do you need for `>` to
   compile, and what does `default(T)` mean for that `T`?
3. Explain why `List<int?>` uses noticeably more memory per element than `List<int>`.
   (Hint: look at the layout of `Nullable<int>`.)

## Deep Dive

Because the annotation is erased, **the boundary of your program is where nullability
actually has to be enforced**. Model binding, JSON deserialization, EF materialisation, and
reflection all construct objects without running your constructors' checks. Inside your own
code the compiler's flow analysis is genuinely useful; at the edges, validate.

`T?` on an unconstrained generic is the subtlest corner. With no constraint, `T?` means "the
default-ish form of T" and the compiler cannot emit `Nullable<T>` because `T` might be a
class. That is why `Dictionary.TryGetValue` uses
`[MaybeNullWhen(false)] out TValue value` instead of `out TValue?` — the nullable-analysis
attributes in `System.Diagnostics.CodeAnalysis` (`NotNullWhen`, `MaybeNull`,
`NotNullIfNotNull`) exist to describe contracts the type system alone cannot.

`Nullable<T>` also has a special relationship with boxing: boxing a `Nullable<int>` that has
no value produces a plain `null` reference, not a box containing an empty nullable. That is
why `((object)(int?)null) == null` is true.

## Common Mistakes

- **Treating `!` as a fix.** The null-forgiving operator silences the compiler and changes
  nothing. Each one is a claim you are asserting without proof.
- **Assuming a non-nullable property cannot be null.** Deserializers say otherwise.
- **Using `<` / `>` on nullables without handling null.** All comparisons are false, so both
  branches of your logic can be wrong at once.
- **`default` where you meant `null`.** For `T = int` that is `0`, which is often a valid
  ID — a silent data bug instead of a `NullReferenceException`.
