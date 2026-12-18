using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace JobTracker.Monitoring;

internal static class MonitoringExtensions
{
    private const string RuntimeMeterName = "System.Runtime";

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

        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"];
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                string.IsNullOrWhiteSpace(serviceName) ? "JobTracker" : serviceName.Trim()))
            .WithMetrics(metrics => metrics
                .AddMeter("Microsoft.AspNetCore.Hosting", RuntimeMeterName, DatabaseHealthMetrics.MeterName,
                    JobTrackerMetrics.MeterName)
                .AddView(instrument =>
                    instrument.Meter.Name == RuntimeMeterName &&
                    instrument.Name is not ("dotnet.process.cpu.time" or "dotnet.process.memory.working_set")
                        ? MetricStreamConfiguration.Drop
                        : null)
                .AddOtlpExporter());
    }

    public static void InitializeJobTrackerMetrics(this WebApplication app)
    {
        // Resolving the provider starts its meter listener before the initial measurements are recorded.
        if (app.Services.GetService<MeterProvider>() is not null)
        {
            app.Services.GetRequiredService<JobTrackerMetrics>().RecordInitialValues();
        }
    }

    public static void MapJobTrackerReadiness(this WebApplication app) =>
        app.MapHealthChecks("/api/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(DatabaseReadinessCheck.Tag),
            ResponseWriter = (context, report) => context.Response.WriteAsJsonAsync(
                new { status = report.Status.ToString().ToLowerInvariant() }, context.RequestAborted)
        }).AllowAnonymous();
}
