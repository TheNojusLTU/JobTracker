using JobTracker.Api;
using JobTracker.Models;
using JobTracker.Services;
using JobTracker.UnitTests.TestSupport;
using NSubstitute;

namespace JobTracker.UnitTests.Services;

public sealed class JobApplicationServiceTests : IDisposable
{
    private readonly IJobApplicationRepository repository = Substitute.For<IJobApplicationRepository>();
    private readonly RecordedMetrics metrics = new();

    public void Dispose() => metrics.Dispose();

    [Fact]
    public async Task GetApplications_ForwardsQueryAndMapsResults()
    {
        var service = new JobApplicationService(repository, metrics.Metrics);
        var dates = new DateRange(new DateTime(2026, 10, 1), new DateTime(2026, 10, 31));
        using var cancellation = new CancellationTokenSource();
        IReadOnlyList<JobApplication> items = [new() { Id = 7, CompanyName = "Acme", UserId = "owner" }];
        repository.ListAsync(
            "owner", "developer", ApplicationStatus.Applied, "Vilnius", dates, null, false, 2, 5, cancellation.Token)
            .Returns(Task.FromResult((items, 12)));

        var result = await service.GetApplicationsAsync(
            "owner", "developer", ApplicationStatus.Applied, "Vilnius", dates, null, false, 2, 5, cancellation.Token);

        await repository.Received(1).ListAsync(
            "owner", "developer", ApplicationStatus.Applied, "Vilnius", dates, null, false, 2, 5, cancellation.Token);
        Assert.Equal(12, result.TotalCount);
        Assert.Equal(2, result.Page);
        Assert.Equal(5, result.PageSize);
        Assert.Equal("Acme", Assert.Single(result.Items).CompanyName);
    }

    [Fact]
    public async Task CreateApplication_AddsNormalizedApplicationForUserAndSaves()
    {
        var service = new JobApplicationService(repository, metrics.Metrics);
        using var cancellation = new CancellationTokenSource();

        var created = await service.CreateApplicationAsync(Request("  Acme  "), "owner", cancellation.Token);

        Assert.Equal("Acme", created.CompanyName);
        Assert.Equal(ApplicationStatus.Saved, created.Status);
        repository.Received(1).Add(Arg.Is<JobApplication>(application =>
            application.UserId == "owner" && application.CompanyName == "Acme" && application.Status == ApplicationStatus.Saved &&
            application.TimelineEntries.Single().NewStatus == ApplicationStatus.Saved));
        await repository.Received(1).SaveChangesAsync(cancellation.Token);
        Assert.Equal(1, metrics.Total("jobtracker.applications.created"));
    }

    [Fact]
    public async Task UpdateApplication_ChangesOwnedApplicationAndSaves()
    {
        var service = new JobApplicationService(repository, metrics.Metrics);
        using var cancellation = new CancellationTokenSource();
        var application = new JobApplication { Id = 7, UserId = "owner", CompanyName = "Acme" };
        repository.GetForUpdateAsync(7, "owner", cancellation.Token).Returns(application);

        var updated = await service.UpdateApplicationAsync(7, Request("Globex", ApplicationStatus.Interview), "owner", cancellation.Token);

        Assert.NotNull(updated);
        Assert.Equal("Globex", updated.CompanyName);
        Assert.Equal(ApplicationStatus.Interview, updated.Status);
        Assert.Equal("Globex", application.CompanyName);
        await repository.Received(1).SaveChangesAsync(cancellation.Token);
        Assert.Equal(1, metrics.Total("jobtracker.applications.status_changes", "Interview"));
    }

    [Fact]
    public async Task UpdateApplication_WithSameStatus_DoesNotCountStatusChange()
    {
        var service = new JobApplicationService(repository, metrics.Metrics);
        var application = new JobApplication { Id = 7, UserId = "owner", Status = ApplicationStatus.Applied };
        repository.GetForUpdateAsync(7, "owner", CancellationToken.None).Returns(application);

        await service.UpdateApplicationAsync(7, Request("Acme", ApplicationStatus.Applied), "owner", CancellationToken.None);

        Assert.Equal(0, metrics.Total("jobtracker.applications.status_changes"));
    }

    [Fact]
    public async Task DeleteApplication_RemovesOwnedApplicationAndSaves()
    {
        var service = new JobApplicationService(repository, metrics.Metrics);
        using var cancellation = new CancellationTokenSource();
        var application = new JobApplication { Id = 7, UserId = "owner" };
        repository.GetForUpdateAsync(7, "owner", cancellation.Token).Returns(application);

        var deleted = await service.DeleteApplicationAsync(7, "owner", cancellation.Token);

        Assert.True(deleted);
        repository.Received(1).Remove(application);
        await repository.Received(1).SaveChangesAsync(cancellation.Token);
    }

    [Fact]
    public async Task ApplicationNotOwnedByUser_IsTreatedAsMissingWithoutWriting()
    {
        var service = new JobApplicationService(repository, metrics.Metrics);
        var token = CancellationToken.None;
        repository.GetAsync(7, "other", token).Returns(Task.FromResult<JobApplication?>(null));
        repository.GetForUpdateAsync(7, "other", token).Returns(Task.FromResult<JobApplication?>(null));

        Assert.Null(await service.GetApplicationAsync(7, "other", token));
        Assert.Null(await service.UpdateApplicationAsync(7, Request("Changed"), "other", token));
        Assert.False(await service.DeleteApplicationAsync(7, "other", token));

        await repository.Received(1).GetAsync(7, "other", token);
        await repository.Received(2).GetForUpdateAsync(7, "other", token);
        repository.DidNotReceive().Remove(Arg.Any<JobApplication>());
        await repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private static ApplicationRequest Request(string company, ApplicationStatus? status = null) =>
        new(company, "Developer", null, null, null, new DateTime(2026, 10, 1), status);
}
