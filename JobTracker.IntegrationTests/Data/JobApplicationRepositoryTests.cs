using JobTracker.Api;
using JobTracker.Data;
using JobTracker.Exceptions;
using JobTracker.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JobTracker.IntegrationTests.Data;

public class JobApplicationRepositoryTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    [Fact]
    public async Task SaveChangesAsync_TranslatesAStaleStatusUpdate()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        using var created = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new { companyName = "Acme", jobTitle = "Developer", applicationDate = "2026-12-01" });
        created.EnsureSuccessStatusCode();
        var response = await created.ReadAsAsync<ApplicationResponse>();

        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var first = await firstDb.JobApplications.SingleAsync(application => application.Id == response.Id);
        var second = await secondDb.JobApplications.SingleAsync(application => application.Id == response.Id);

        first.RecordStatus(ApplicationStatus.Applied);
        await new JobApplicationRepository(firstDb).SaveChangesAsync(CancellationToken.None);
        second.RecordStatus(ApplicationStatus.Interview);

        var repository = new JobApplicationRepository(secondDb);
        var exception = await Assert.ThrowsAsync<ApplicationConcurrencyException>(
            () => repository.SaveChangesAsync(CancellationToken.None));

        Assert.IsType<DbUpdateConcurrencyException>(exception.InnerException);
    }
}
