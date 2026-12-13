using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace JobTracker.Monitoring;

internal static class MonitoringExtensions
{
    public static void AddJobTrackerMonitoring(this WebApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessCheck>(
            DatabaseReadinessCheck.Name, tags: [DatabaseReadinessCheck.Tag], timeout: TimeSpan.FromSeconds(3));
        builder.Services.AddSingleton<JobTrackerMetrics>();

        // Keep export and scheduled database probes opt-in when no collector is configured.
        if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            return;
        }

        builder.Services.Configure<HealthCheckPublisherOptions>(options =>
        {
            options.Delay = TimeSpan.Zero;
            options.Period = TimeSpan.FromSeconds(10);
            options.Predicate = check => check.Tags.Contains(DatabaseReadinessCheck.Tag);
        });
        builder.Services.AddSingleton<IHealthCheckPublisher, DatabaseHealthMetrics>();

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("JobTracker"))
            .WithMetrics(metrics => metrics
                .AddMeter("Microsoft.AspNetCore.Hosting", "System.Runtime", DatabaseHealthMetrics.MeterName,
                    JobTrackerMetrics.MeterName)
                .AddOtlpExporter());
    }

    public static void MapJobTrackerReadiness(this WebApplication app) =>
        app.MapHealthChecks("/api/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(DatabaseReadinessCheck.Tag),
            ResponseWriter = (context, report) => context.Response.WriteAsJsonAsync(
                new { status = report.Status.ToString().ToLowerInvariant() }, context.RequestAborted)
        }).AllowAnonymous();
}
