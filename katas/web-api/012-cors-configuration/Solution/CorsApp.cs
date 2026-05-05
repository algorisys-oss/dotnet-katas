using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Solution;

public static class CorsApp
{
    public const string AllowFrontend = "AllowFrontend";
    public const string AllowAnything = "AllowAnything";

    public static void Configure(IServiceCollection services)
    {
        services.AddCors(options =>
        {
            // Production-style: explicit allowed origins, methods, headers; allow credentials.
            options.AddPolicy(AllowFrontend, policy =>
                policy.WithOrigins("https://app.example.com", "https://admin.example.com")
                      .WithMethods("GET", "POST", "PUT", "DELETE")
                      .WithHeaders("Authorization", "Content-Type", "X-Trace-Id")
                      .AllowCredentials());

            // Wide-open: development convenience. Cannot combine with AllowCredentials.
            options.AddPolicy(AllowAnything, policy =>
                policy.AllowAnyOrigin()
                      .AllowAnyMethod()
                      .AllowAnyHeader());
        });
    }

    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/public", () => Results.Ok(new { Message = "public" }))
            .RequireCors(AllowAnything);

        app.MapPost("/private", () => Results.Ok(new { Message = "private" }))
            .RequireCors(AllowFrontend);
    }
}
