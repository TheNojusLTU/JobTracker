using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace JobTracker.Monitoring;

internal sealed class DatabaseHealthMetrics(IMeterFactory meterFactory) : IHealthCheckPublisher
{
    internal const string MeterName = "JobTracker.Health";

    private readonly Gauge<int> databaseReady = meterFactory.Create(MeterName).CreateGauge<int>(
        "jobtracker.database.ready", unit: "1",
        description: "Latest PostgreSQL connectivity probe. 1 means reachable and 0 means the check failed or timed out.");

    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        if (report.Entries.TryGetValue(DatabaseReadinessCheck.Name, out var database))
        {
            databaseReady.Record(database.Status == HealthStatus.Healthy ? 1 : 0);
        }

        return Task.CompletedTask;
    }
}
