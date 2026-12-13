using JobTracker.Models;
using JobTracker.Services;
using JobTracker.UnitTests.TestSupport;

namespace JobTracker.UnitTests.Monitoring;

public class JobTrackerMetricsTests
{
    [Fact]
    public void Counters_AddValuesWithTags()
    {
        using var recorded = new RecordedMetrics();

        recorded.Metrics.ApplicationsImported(12);
        recorded.Metrics.InterviewScheduled(InterviewType.Video);
        recorded.Metrics.InterviewScheduled(InterviewType.Phone);
        recorded.Metrics.DocumentUploaded();

        Assert.Equal(12, recorded.Total("jobtracker.applications.imported"));
        Assert.Equal(2, recorded.Total("jobtracker.interviews.scheduled"));
        Assert.Equal(1, recorded.Total("jobtracker.interviews.scheduled", "Video"));
        Assert.Equal(1, recorded.Total("jobtracker.documents.uploaded"));
    }

    [Fact]
    public void ActiveImportsGauge_ReadsCurrentCount()
    {
        var activeImports = new ActiveImports();
        using var recorded = new RecordedMetrics(activeImports);
        activeImports.TryStart("first");
        activeImports.TryStart("second");

        Assert.Equal(2, recorded.Total("jobtracker.imports.active"));
    }
}
