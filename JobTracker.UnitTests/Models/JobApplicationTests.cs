using JobTracker.Models;

namespace JobTracker.UnitTests.Models;

public class JobApplicationTests
{
    [Fact]
    public void AddStatusEntry_RecordsPreviousAndCurrentStatus()
    {
        var application = new JobApplication();
        application.RecordStatus(ApplicationStatus.Offer);

        application.AddStatusEntry(ApplicationStatus.Interview);

        var entry = Assert.Single(application.TimelineEntries);
        Assert.Equal(ApplicationStatus.Interview, entry.PreviousStatus);
        Assert.Equal(ApplicationStatus.Offer, entry.NewStatus);
        Assert.Null(entry.Note);
        Assert.Equal(TimeSpan.Zero, entry.RecordedAt.Offset);
    }
}
