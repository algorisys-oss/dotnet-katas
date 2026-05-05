---
id: core/011-custom-attributes
title: "Define a [Column] attribute and read it back to map a POCO to a SQL table"
topic: core
subtopic: reflection
difficulty: mid
companies: []
tags: [attribute, reflection, metadata, mapping]
estimated_minutes: 15
---

## Problem

Build a tiny mapping layer:

```csharp
[Table("orders")]
public class OrderRow
{
    [Column("order_id", IsKey = true, Order = 0)]
    public int Id { get; set; }

    [Column("customer", Order = 1)]
    public string Customer { get; set; }

    [Column("total_cents", Order = 2)]
    public int Total { get; set; }

    public string Internal { get; set; }   // not exported
}

string tableName = AttributeReader.GetTableName(typeof(OrderRow));
var columns = AttributeReader.GetColumns(typeof(OrderRow));   // ordered by Order
string key = AttributeReader.GetKeyColumn(typeof(OrderRow));
```

Define `[Table]` and `[Column]` from scratch. Implement the reader. Then explain when this approach is correct, and when a source generator is the right choice instead.

## Clarifying Questions

- Should `[Column]` apply to fields too, or only properties?
- Multiple `[Column]` per property — supported, or not?
- Inheritance — does a base class's `[Column]` apply to a derived property?
- Are property names sufficient if the attribute is missing? (Convention over configuration.)

## Solution

```csharp
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class ColumnAttribute : Attribute
{
    public string Name { get; }
    public bool IsKey { get; init; }
    public int Order { get; init; }

    public ColumnAttribute(string name) => Name = name;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class TableAttribute : Attribute
{
    public string Name { get; }
    public TableAttribute(string name) => Name = name;
}

public static IReadOnlyList<(string Column, PropertyInfo Property, bool IsKey)> GetColumns(Type t) =>
    t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => new { Property = p, Attr = p.GetCustomAttribute<ColumnAttribute>() })
        .Where(x => x.Attr is not null)
        .OrderBy(x => x.Attr!.Order)
        .Select(x => (x.Attr!.Name, x.Property, x.Attr.IsKey))
        .ToList();
```

## Walkthrough

An attribute is a class that derives from `System.Attribute` and is *baked into metadata* at compile time. The compiler stores attributes in the assembly's metadata tables alongside the type, method, or property they decorate. They don't exist as runtime objects until `GetCustomAttribute*` is called — that's when the runtime reads metadata and instantiates the attribute class.

```text
Source:
  [Column("order_id", IsKey = true, Order = 0)]
  public int Id { get; set; }

Metadata table after compile:
  Property "Id" → CustomAttribute slot:
    Constructor: ColumnAttribute(string)
    CtorArgs:    ["order_id"]
    NamedArgs:   { IsKey = true, Order = 0 }
```

`GetCustomAttribute<T>()` walks the metadata, reflects on the attribute type, calls its constructor with the saved ctor-args, then sets named-arg properties. So *every call* allocates a fresh attribute instance — caching matters in hot paths.

**`AttributeUsage`** controls where the attribute can be applied:

- `AttributeTargets.Property` — only on properties. Reject on classes/methods at compile time.
- `AllowMultiple = false` — `[Column("a"), Column("b")]` on the same property is a compile error.
- `Inherited = true` — derived classes "see" the base class's attributes through `GetCustomAttribute`.

The combination `(AttributeTargets, AllowMultiple, Inherited)` is the contract — set it intentionally per attribute, don't accept the defaults.

**Constructor vs named arguments.** Constructor params are positional (`new ColumnAttribute("order_id")`); they go into `CtorArgs` in metadata. Init-only/auto properties are *named* (`{ IsKey = true }`), going into `NamedArgs`. The split matters because:

- Ctor args must be *constants* — primitives, strings, types, enum values, or arrays of those. Cannot be `DateTime.Now` or `new T()`.
- Named arg properties must have public `set` or `init`. Use `init` for immutability after construction.

**Reading is O(metadata-table-size)** for the first call, then JIT'd into a fast path. The `GetCustomAttribute<T>` method internally caches at the `MemberInfo` level. Repeated calls on the same `PropertyInfo` are cheap; repeated calls on freshly-fetched `PropertyInfo`s are not, because each `GetProperty(name)` allocates.

For real-world ORMs and serialisers, you cache the `(Type → Mapping)` once at startup. The kata's `GetColumns` is correct but not cached — for production, wrap it in `ConcurrentDictionary<Type, ...>`.

## Tradeoffs

- **Attributes are compile-time-fixed metadata.** You can't change `[Column("name")]` based on configuration without modifying the source. For runtime configuration, you need a separate mapping registry (e.g., EF Core's `OnModelCreating`).
- **Reflection-based reading is allocation-heavy.** `GetCustomAttribute<T>` allocates the attribute instance every call. Cache aggressively.
- **Source generators replace this pattern entirely** for hot paths. Attribute-driven generators (e.g., `[GenerateMapper]`) read attributes at build time and emit zero-reflection code that runs at full speed.
- **Discoverability suffers** when attributes drive behaviour invisibly — e.g., `[Required]` validation that runs only when a specific middleware is registered. Document the attribute-handler relationship explicitly.

## Alternatives

1. **Fluent registration API.** `modelBuilder.Entity<OrderRow>().HasKey(o => o.Id);` — code-first instead of attribute-first. EF Core supports both. Pro: discoverable, debuggable, type-safe. Con: separation between type and its mapping.
2. **Source-generated mapping** — `[Mapper] partial class OrderMapper` (Mapperly). Build-time code-gen reads your attributes and emits the mapping. Zero reflection at runtime; AOT-safe.
3. **Convention-based mapping** — no attributes, just naming conventions. `Id` → primary key, snake_case. Lower ceremony, less explicit; works well for greenfield codebases that control naming.
4. **Annotation processor pattern** — Java-style, not idiomatic in .NET. Mention only as a contrast.

## Follow-up Questions

- What's the difference between `GetCustomAttribute<T>` and `GetCustomAttributes<T>`? When does each return null vs an empty array?
- An attribute is applied with `AllowMultiple = false`, but you `GetCustomAttributes<T>()` (plural). What happens?
- Why must attribute constructor arguments be constants? What does the C# spec call this restriction?
- How would you implement attribute *inheritance* across a chain of base classes when `Inherited = false`?
- What does `[Conditional("DEBUG")]` do that's structurally different from a regular custom attribute?

## Common Mistakes

- Forgetting `[AttributeUsage(...)]` on a custom attribute — defaults to `AttributeTargets.All`, allowing it to be applied anywhere, which is rarely what you want.
- Using mutable properties on attributes. `public string Name { get; set; }` lets reflection consumers accidentally mutate the cached instance. Prefer `init` or constructor-only.
- Caching `MemberInfo` across assembly unloads (in plugin scenarios) — invalid references after unload.
- `GetCustomAttribute<T>(inherit: false)` when you actually want inheritance traversal. Default of `inherit: true` is usually correct; opt out only when you know.
- Allocating attribute instances per call in hot loops — measure first, then cache the result.
