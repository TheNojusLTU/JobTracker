using JobTracker.Models;

namespace JobTracker.UnitTests.Models;

public class JobApplicationTests
{
    [Fact]
    public void RecordStatus_LogsFirstStatusOfNewApplication()
    {
        var application = new JobApplication();

        application.RecordStatus(ApplicationStatus.Saved);

        var change = Assert.Single(application.StatusChanges);
        Assert.Equal(ApplicationStatus.Saved, change.Status);
        Assert.Equal(DateTimeKind.Utc, change.ChangedAt.Kind);
    }

    [Fact]
    public void RecordStatus_OnlyLogsRealChangesOfSavedApplication()
    {
        var application = new JobApplication { Id = 7, Status = ApplicationStatus.Applied };

        application.RecordStatus(ApplicationStatus.Applied);
        application.RecordStatus(ApplicationStatus.Interview);

        var change = Assert.Single(application.StatusChanges);
        Assert.Equal(ApplicationStatus.Interview, change.Status);
        Assert.True(application.HasReachedInterview);
    }
}
