using System.Diagnostics.Metrics;
using JobTracker.Models;
using JobTracker.Services;

namespace JobTracker.Monitoring;

public sealed class JobTrackerMetrics
{
    public const string MeterName = "JobTracker";

    private readonly Counter<long> applicationsCreated;
    private readonly Counter<long> applicationsImported;
    private readonly Counter<long> statusChanges;
    private readonly Counter<long> interviewsScheduled;
    private readonly Counter<long> documentsUploaded;

    public JobTrackerMetrics(IMeterFactory meterFactory, ActiveImports activeImports)
    {
        var meter = meterFactory.Create(MeterName);
        applicationsCreated = meter.CreateCounter<long>(
            "jobtracker.applications.created", unit: "{application}", description: "Applications created by hand.");
        applicationsImported = meter.CreateCounter<long>(
            "jobtracker.applications.imported", unit: "{application}", description: "Applications created by CSV import.");
        statusChanges = meter.CreateCounter<long>(
            "jobtracker.applications.status_changes", unit: "{change}", description: "Status changes, tagged with the new status.");
        interviewsScheduled = meter.CreateCounter<long>(
            "jobtracker.interviews.scheduled", unit: "{interview}", description: "Interviews added, tagged with the interview type.");
        documentsUploaded = meter.CreateCounter<long>(
            "jobtracker.documents.uploaded", unit: "{document}", description: "Documents uploaded.");
        meter.CreateObservableGauge(
            "jobtracker.imports.active", () => activeImports.Count, unit: "{import}", description: "CSV imports running on this instance.");
    }

    public void ApplicationCreated() => applicationsCreated.Add(1);

    public void ApplicationsImported(int count) => applicationsImported.Add(count);

    public void StatusChanged(ApplicationStatus status) =>
        statusChanges.Add(1, new KeyValuePair<string, object?>("status", status.ToString()));

    public void InterviewScheduled(InterviewType type) =>
        interviewsScheduled.Add(1, new KeyValuePair<string, object?>("type", type.ToString()));

    public void DocumentUploaded() => documentsUploaded.Add(1);
}
