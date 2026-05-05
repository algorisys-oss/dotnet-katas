---
id: web-api/022-validation-pipelines
title: "Validation pipelines — DataAnnotations vs FluentValidation, ApiController auto-400"
topic: web-api
subtopic: validation
difficulty: mid
companies: []
tags: [validation, fluentvalidation, dataannotations, apicontroller, problem-details]
estimated_minutes: 20
---

## Problem

> "How do you handle model validation in ASP.NET Core Web API?"

Show two patterns:

1. **DataAnnotations** + `[ApiController]` — declarative, simple, built-in.
2. **FluentValidation** — programmatic, composable, easier to test.

Pick one and explain why teams move from DataAnnotations to FluentValidation as APIs grow.

## Solution

```csharp
public sealed record RegisterUser(string Email, string Password, int Age, string? Country);

public class RegisterUserValidator : AbstractValidator<RegisterUser>
{
    public RegisterUserValidator()
    {
        RuleFor(u => u.Email).NotEmpty().EmailAddress();
        RuleFor(u => u.Password).NotEmpty().MinimumLength(8)
            .Must(HaveLetterAndDigit).WithMessage("password must include letter + digit");
        RuleFor(u => u.Age).GreaterThanOrEqualTo(13).LessThanOrEqualTo(120);
        RuleFor(u => u.Country).Must(c => c == null || c.Length == 2);
    }
}

// Endpoint:
app.MapPost("/users", async (RegisterUser dto, IValidator<RegisterUser> validator) =>
{
    var result = await validator.ValidateAsync(dto);
    if (!result.IsValid)
    {
        var errors = result.Errors.GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
        return Results.ValidationProblem(errors);
    }
    return Results.Created(...);
});
```

## Walkthrough

### DataAnnotations — the built-in option

```csharp
public class RegisterUser
{
    [Required, EmailAddress]
    public string Email { get; set; }

    [Required, MinLength(8)]
    public string Password { get; set; }

    [Range(13, 120)]
    public int Age { get; set; }
}
```

With `[ApiController]` on a controller, ASP.NET Core auto-validates and returns 400 with `ValidationProblemDetails` for invalid model state. Zero boilerplate.

✅ **Built in** — no NuGet package.
✅ **Declarative** — annotations on the model.
✅ **`[ApiController]` integrates** — auto-400 responses.
❌ **Limited expressiveness** — no cross-field rules without custom attributes.
❌ **Hard to test** — annotations need a model-state validation harness.
❌ **Mixed concerns** — domain model carries validation metadata.

### FluentValidation — the production-grade alternative

```csharp
public class RegisterUserValidator : AbstractValidator<RegisterUser>
{
    public RegisterUserValidator()
    {
        RuleFor(u => u.Email).NotEmpty().EmailAddress();
        RuleFor(u => u.Password).MinimumLength(8).Must(HaveDigit);
    }
}
```

Validators are separate classes that you can:

- **Compose**: `RuleFor(u => u.Address).SetValidator(new AddressValidator());`
- **Test**: instantiate, call `Validate(model)`, inspect errors.
- **Extend**: per-context rules (`When(u => u.Age > 18, () => RuleFor(...))`).

✅ **Cleaner separation** — validators are not on the model.
✅ **Far more expressive** — cross-field rules, conditional rules, async validators.
✅ **Easy unit tests** — `validator.TestValidate(input).ShouldHaveValidationErrorFor(...)`.
✅ **Async** — call `IsCustomerAlreadyRegisteredAsync` inside a rule.
❌ **Extra package** — `FluentValidation` + `FluentValidation.AspNetCore`.
❌ **One more concept** to learn.

### Cross-field rules — where DataAnnotations falls short

```csharp
// FluentValidation:
RuleFor(u => u.ConfirmPassword)
    .Equal(u => u.Password)
    .WithMessage("passwords don't match");
```

DataAnnotations needs `[CompareAttribute]` for this specific case (built-in) or a custom attribute. Many cross-field cases (start-date < end-date, age + country combinations, conditional required fields) require custom attributes.

FluentValidation handles them with one fluent line.

### Async validation

```csharp
RuleFor(u => u.Email)
    .MustAsync(async (email, ct) => !await _users.ExistsAsync(email, ct))
    .WithMessage("email already registered");
```

DataAnnotations doesn't support async validation cleanly. FluentValidation does — useful when validation needs to hit the DB.

### Where to register

For controllers + DataAnnotations: zero registration. `[ApiController]` does it.

For minimal APIs + FluentValidation: register validators in DI:

```csharp
services.AddValidatorsFromAssemblyContaining<RegisterUserValidator>();
```

This scans the assembly for all `AbstractValidator<T>` types and registers them. Then `IValidator<RegisterUser>` resolves automatically.

For controllers + FluentValidation: same DI registration plus `services.AddFluentValidationAutoValidation()` to wire up auto-400 like DataAnnotations gets from `[ApiController]`.

### Returning the right error shape

ASP.NET Core has a standard error shape: `ValidationProblemDetails` (RFC 7807):

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "Email": ["email format invalid"],
    "Password": ["password must include letter + digit"]
  }
}
```

`Results.ValidationProblem(errors)` returns this. `[ApiController]` auto-returns it. Custom validation should produce this shape consistently across endpoints — clients can parse it once.

### When to skip both

For very simple validation in tiny apps:

```csharp
app.MapPost("/things", (ThingDto dto) =>
{
    if (string.IsNullOrEmpty(dto.Name))
        return Results.BadRequest("name required");
    // ...
});
```

Direct checks are fine when there are 1-2 validations per endpoint. Once you have ≥ 3 fields with rules, validators pay for themselves.

### Mixing DTO and Domain

A common anti-pattern: putting validation attributes on domain entities.

```csharp
// Bad — domain entity has API/UI concerns leaking in.
public class User
{
    [Required, EmailAddress] public string Email { get; set; }
}
```

The domain entity should encapsulate business invariants in its constructor / methods. Validation attributes are for the API DTO that the controller binds — a separate type.

```csharp
public class User { ... }                              // domain entity
public sealed record RegisterUserRequest(...)          // API DTO
public class RegisterUserValidator : AbstractValidator<RegisterUserRequest> { ... }
```

The API validates the request DTO; if valid, maps to a domain entity that enforces its own rules.

## Tradeoffs

- **DataAnnotations for tiny / CRUD-heavy** APIs.
- **FluentValidation for richer rules, async, testability**.
- **ProblemDetails error shape** is standard — use it.
- **Validators on DTOs**, not domain entities.
- **Don't mix** — pick one approach per project.

## Alternatives

1. **Mediatr pipeline behaviour** — runs validators before the handler. Common in CQRS codebases.
2. **MiniValidation** library — DataAnnotations-style validation as a single call (no `[ApiController]` magic needed in minimal APIs).
3. **Custom attributes** for DataAnnotations — works but verbose.
4. **Ardalis.GuardClauses** for invariants in domain code (different layer).

## Follow-up Questions

- Where should phone-number format validation live: DTO validator or domain entity?
- An async validator hits the DB on every keystroke (autocomplete). Bad? (Yes — debounce on the client; only validate on submit.)
- A test sends an empty body. What does `[ApiController]` return? (400 with body-malformed error.)
- Why is `Results.ValidationProblem(errors)` better than `Results.BadRequest(string)`? (Structured; clients can parse per-field.)

## Common Mistakes

- **Two systems running** — DataAnnotations on the model, FluentValidation in services. Errors duplicate.
- **Validation logic in the controller** — should be in the validator.
- **Throwing exceptions for validation** — slow, wrong shape; return 400 cleanly.
- **No structured error shape** — clients parse strings.
- **Async validation of every keystroke** — DB load.
