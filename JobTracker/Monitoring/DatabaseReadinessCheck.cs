using JobTracker.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace JobTracker.Monitoring;

internal sealed class DatabaseReadinessCheck(ApplicationDbContext dbContext) : IHealthCheck
{
    internal const string Name = "database";
    internal const string Tag = "ready";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await dbContext.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Database connection unavailable.");
}
