using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace JobTracker.IntegrationTests;

public class ProgramTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_WhenDatabaseIsReachable_ReturnsHealthy()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("healthy", body.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Readiness_WhenDatabaseCheckFails_Returns503WithoutExposingDetails()
    {
        await using var unavailable = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<HealthCheckServiceOptions>(options =>
            {
                var database = Assert.Single(options.Registrations, registration => registration.Name == "database");
                options.Registrations.Remove(database);
                options.Registrations.Add(new HealthCheckRegistration(
                    database.Name, _ => new UnavailableDatabaseCheck(), database.FailureStatus, database.Tags));
            })));
        using var client = unavailable.CreateClient();

        using var readiness = await client.GetAsync("/api/health/ready");
        using var liveness = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        using var body = JsonDocument.Parse(await readiness.Content.ReadAsStringAsync());
        var property = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("status", property.Name);
        Assert.Equal("unhealthy", property.Value.GetString());
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }

    private sealed class UnavailableDatabaseCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
            Task.FromResult(HealthCheckResult.Unhealthy("Database connection unavailable."));
    }
}
