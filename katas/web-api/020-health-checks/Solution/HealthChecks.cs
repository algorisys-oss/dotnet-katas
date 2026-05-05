using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Solution;

// Probes that the health checks consult. Outside tests, these would call the real DB / API.
public class DatabaseProbe
{
    public bool IsHealthy { get; set; } = true;
    public string? FailureReason { get; set; }
}

public class DownstreamProbe
{
    public bool IsHealthy { get; set; } = true;
    public string? FailureReason { get; set; }
}

public class DatabaseHealthCheck : IHealthCheck
{
    private readonly DatabaseProbe _probe;
    public DatabaseHealthCheck(DatabaseProbe probe) => _probe = probe;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(_probe.IsHealthy
            ? HealthCheckResult.Healthy("DB reachable")
            : HealthCheckResult.Unhealthy(_probe.FailureReason ?? "DB unreachable"));
}

public class DownstreamHealthCheck : IHealthCheck
{
    private readonly DownstreamProbe _probe;
    public DownstreamHealthCheck(DownstreamProbe probe) => _probe = probe;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(_probe.IsHealthy
            ? HealthCheckResult.Healthy("downstream reachable")
            // Degraded ≠ unhealthy. Returns 200 with body "Degraded".
            // Use it for "still serving but with reduced capability".
            : HealthCheckResult.Degraded(_probe.FailureReason ?? "downstream timing out"));
}
