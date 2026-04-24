---
id: web-api/004-model-binding-edge-cases
title: "Your API accepts arrays in the query string. Why does `?ids=1&ids=2&ids=3` work but `?ids=1,2,3` doesn't?"
topic: web-api
subtopic: model-binding
difficulty: mid
companies: [Flipkart, Microsoft]
tags: [model-binding, query-string, arrays, frombody, fromquery]
estimated_minutes: 20
---

## Problem

The team ships this endpoint:

```csharp
app.MapGet("/orders", (int[] ids) => ids);
```

A partner integration sends `GET /orders?ids=1,2,3` and gets `[]` back. They try `?ids=1&ids=2&ids=3` and it works. The interviewer asks:

1. Why does one shape bind and the other doesn't?
2. How would you make both shapes work?
3. Nested DTO: `GET /search?filter.min=10&filter.max=20&tags=a&tags=b` — what does the default bind look like?
4. What changes if the endpoint is a controller vs a minimal API?

## Clarifying Questions

- Do we control the partner's query shape, or must we accept whatever they send?
- Is this a stable public API (OpenAPI contract matters) or internal?
- Do we want `filter[min]=10&filter[max]=20` (Rails-ish) or `filter.min=10&filter.max=20` (ASP.NET default)?

## Solution

For the query-string case, add a custom `IModelBinder` or a `TryParse` helper on a wrapper type. Cleanest in minimal APIs:

```csharp
public readonly record struct IntList(IReadOnlyList<int> Values)
{
    public static bool TryParse(string? s, IFormatProvider? _, out IntList value)
    {
        if (string.IsNullOrEmpty(s)) { value = new IntList(Array.Empty<int>()); return true; }
        var parts = s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ints = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], out ints[i])) { value = default; return false; }
        value = new IntList(ints);
        return true;
    }
}

app.MapGet("/orders", (IntList ids) => ids.Values);
// Accepts:
//   /orders?ids=1,2,3           → IntList([1,2,3])   (TryParse path)
//   /orders?ids=1&ids=2&ids=3   → only the LAST wins with TryParse path — see walkthrough
```

For the "repeated key" shape to also work, keep the `int[]` parameter; for the comma-separated shape, either accept `string` and split, or use the `IntList` wrapper above. The clean answer is *pick one* and document it in the OpenAPI schema. If you must support both, accept `string ids` and split on either repeat or comma in handler code.

## Walkthrough

Minimal APIs bind query-string values using three rules, in priority order:

1. **`TryParse(string, IFormatProvider?, out T)`** on the parameter type — if present, the raw query value is handed to it.
2. **`BindAsync(HttpContext)`** static on the parameter type — for richer bindings.
3. **Array / collection parameter** — ASP.NET binds *repeated query keys* (`?ids=1&ids=2`) to an array. The default `QueryCollection` maps `ids` to a `StringValues` containing both entries.

There is no default binder for "comma-separated in a single key → array". `?ids=1,2,3` populates `StringValues("1,2,3")` — a single-entry sequence. Binding to `int[]` fails to parse `"1,2,3"` as `int` and falls back to `default(int[])` → `null` / empty depending on nullability.

```text
Query string            StringValues lookup for "ids"       Bind to int[]
───────────────────────────────────────────────────────────────────────────
?ids=1,2,3              ["1,2,3"]                           TryParse("1,2,3", int) = false → []
?ids=1&ids=2&ids=3      ["1", "2", "3"]                     TryParse each → [1, 2, 3]
?ids=1&ids=2,3          ["1", "2,3"]                        [1, default]  (silent bug)
```

**Nested DTOs.** For `[FromQuery] SearchRequest req` where `SearchRequest { Filter { Min, Max }; string[] Tags }`, the binder walks the object tree and binds dotted names:

```text
filter.min=10  → req.Filter.Min = 10
filter.max=20  → req.Filter.Max = 20
tags=a&tags=b  → req.Tags = ["a","b"]
```

Minimal APIs don't auto-bind complex types from query strings — you need `[AsParameters]` in .NET 7+:

```csharp
app.MapGet("/search", ([AsParameters] SearchRequest req) => ...);
```

Controllers bind complex types from query by default when `[FromQuery]` is applied or the `[ApiController]` inference hits query.

**Controller differences.** `[ApiController]` enforces source inference: complex types default to body, simple types default to route/query. You can control with `[FromQuery]`, `[FromRoute]`, `[FromBody]`, `[FromHeader]`, `[FromForm]`. The binder in controllers is pluggable via `IModelBinder`/`IModelBinderProvider`, so custom logic is a class rather than an interface method on the DTO.

## Tradeoffs

- **Repeated key (`ids=1&ids=2`)** — canonical HTTP idiom, supported by every client library, mirrors OpenAPI `style=form, explode=true`. Prefer this.
- **Comma-separated (`ids=1,2,3`)** — shorter URLs, harder to escape when values contain commas, mirrors OpenAPI `style=form, explode=false`. Common in partner APIs that came from Java / PHP conventions.
- **Custom `TryParse` or `BindAsync`** keeps the handler signature clean but hides behaviour. Document it — and in minimal APIs, wire `WithOpenApi(o => ...)` to emit the right schema.
- **Accepting both** sounds polite but widens the input surface. Every bug you have in the endpoint now has two code paths.

## Alternatives

1. **Use a POST with JSON body** for multi-valued filters. Idiomatic, no URL length limits, easy validation. Loses cacheability.
2. **Custom `IModelBinder`** in controllers:
   ```csharp
   public class CsvArrayBinder : IModelBinder { /* splits comma-separated */ }
   ```
   Applied via `[ModelBinder(typeof(CsvArrayBinder))]` on the parameter. More boilerplate than `TryParse` but clean when the binding logic is shared.
3. **OData / Sieve** for rich query syntax (`$filter=id eq 5 or id eq 7`). Powerful; steep complexity; usually wrong unless the API is explicitly query-rich.
4. **GraphQL** if the query shape is what's driving complexity. Different trade space entirely.

## Follow-up Questions

- How does `[BindRequired]` differ from `[Required]` on a DTO property?
- Why does `[FromBody]` disallow multiple complex parameters in the same action?
- Under what condition does `ModelState.IsValid` return `false` but the action still runs? (Hint: `[ApiController]` changes this.)
- Show how to return RFC 7807 `ProblemDetails` with field-level binding errors in both MVC and minimal APIs.
- Trace the calls: user submits `POST /orders` with multipart/form-data. What's the binder pipeline from `Invoke` to your action?

## Common Mistakes

- Writing `public IActionResult Get([FromQuery] int[] ids)` and testing only with repeated keys, then shipping to a partner who sends CSV.
- Assuming `TryParse` runs *after* the collection binder. It runs *instead* — once you add `TryParse`, the collection path is gone.
- Forgetting that `StringValues` with `""` and with `null` are different; binders collapse them in surprising ways.
- Using `[FromForm]` and `[FromBody]` on the same action. The request can only be one content type.
- Letting model validation silently succeed for missing fields because the DTO has default value types. Always use `required` modifier on DTOs.
