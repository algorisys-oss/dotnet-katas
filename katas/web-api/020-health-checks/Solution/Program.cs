using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Solution;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<DatabaseProbe>();
builder.Services.AddSingleton<DownstreamProbe>();

builder.Services.AddHealthChecks()
    // Liveness — "is the process alive?" Should be cheap, no dependencies.
    // If this fails, the orchestrator restarts the container.
    .AddCheck("liveness", () => HealthCheckResult.Healthy("alive"), tags: new[] { "live" })

    // Readiness — "is this instance ready to serve traffic?"
    // Includes dependency checks (DB, downstream APIs).
    // If this fails, the load balancer should stop sending traffic — but DON'T restart.
    .AddCheck<DatabaseHealthCheck>("database", tags: new[] { "ready" })
    .AddCheck<DownstreamHealthCheck>("downstream", tags: new[] { "ready" });

var app = builder.Build();

// Liveness endpoint — only the "live" tag.
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
});

// Readiness endpoint — only the "ready" tag.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

// Combined — runs everything, useful for diagnostics.
app.MapHealthChecks("/health");

app.Run();

public partial class Program;
