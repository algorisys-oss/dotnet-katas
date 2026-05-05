using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Solution;

public class ResourceNotFoundException : Exception
{
    public string Resource { get; }
    public ResourceNotFoundException(string resource) : base($"{resource} not found") => Resource = resource;
}

public class ValidationException : Exception
{
    public Dictionary<string, string[]> Errors { get; }
    public ValidationException(Dictionary<string, string[]> errors)
        : base("Validation failed") => Errors = errors;
}

public class GlobalExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, problem) = exception switch
        {
            ResourceNotFoundException nf => (
                StatusCodes.Status404NotFound,
                (ProblemDetails)new ProblemDetails { Title = "Not Found", Detail = nf.Message, Status = 404 }),

            ValidationException ve => (
                StatusCodes.Status400BadRequest,
                (ProblemDetails)CreateValidationProblem(ve)),

            UnauthorizedAccessException => (
                StatusCodes.Status401Unauthorized,
                (ProblemDetails)new ProblemDetails { Title = "Unauthorized", Status = 401 }),

            _ => (
                StatusCodes.Status500InternalServerError,
                (ProblemDetails)new ProblemDetails
                {
                    Title = "Internal Server Error",
                    Detail = "An unexpected error occurred. Try again later.",
                    Status = 500
                })
        };

        httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = "application/problem+json";
        // Serialise by runtime type so ValidationProblemDetails.Errors survives.
        await JsonSerializer.SerializeAsync(
            httpContext.Response.Body, problem, problem.GetType(),
            cancellationToken: cancellationToken);
        return true;
    }

    private static ValidationProblemDetails CreateValidationProblem(ValidationException ve) =>
        new(ve.Errors)
        {
            Title = "Validation Failed",
            Status = 400
        };
}

public static class GlobalExceptionApp
{
    public static void Configure(IServiceCollection services)
    {
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();
    }

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/products/{id:int}", (int id) =>
        {
            if (id == 404) throw new ResourceNotFoundException($"Product {id}");
            if (id == 401) throw new UnauthorizedAccessException();
            if (id == 400) throw new ValidationException(new() { ["id"] = new[] { "must be > 1000" } });
            if (id == 500) throw new InvalidOperationException("internal boom");
            return Results.Ok(new { Id = id, Name = $"Product {id}" });
        });
    }
}
