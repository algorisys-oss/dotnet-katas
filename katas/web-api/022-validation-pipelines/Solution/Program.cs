using FluentValidation;
using Solution;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddValidatorsFromAssemblyContaining<RegisterUserValidator>();
builder.Services.AddScoped<IValidator<RegisterUser>, RegisterUserValidator>();

var app = builder.Build();

// DataAnnotations-style validation via [ApiController]-equivalent in minimal APIs:
// the model binder runs validation; failures appear in HttpContext.Items if you wire it.
// Cleanest pattern: validate explicitly using IValidator<T> from FluentValidation.
app.MapPost("/users", async (RegisterUser dto, IValidator<RegisterUser> validator) =>
{
    var result = await validator.ValidateAsync(dto);
    if (!result.IsValid)
    {
        var errors = result.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
        return Results.ValidationProblem(errors);
    }
    return Results.Created($"/users/{42}", new { id = 42, dto.Email });
});

app.Run();

public partial class Program;
