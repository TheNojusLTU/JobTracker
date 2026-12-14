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
            "jobtracker.applications.created", unit: "{application}",
            description: "Applications saved through the manual creation form or API.");
        applicationsImported = meter.CreateCounter<long>(
            "jobtracker.applications.imported", unit: "{application}",
            description: "Application rows committed by successful CSV imports.");
        statusChanges = meter.CreateCounter<long>(
            "jobtracker.applications.status_changes", unit: "{change}",
            description: "Saved changes to an existing application's status, grouped by the new status.");
        interviewsScheduled = meter.CreateCounter<long>(
            "jobtracker.interviews.scheduled", unit: "{interview}",
            description: "Newly saved interviews, grouped by interview type.");
        documentsUploaded = meter.CreateCounter<long>(
            "jobtracker.documents.uploaded", unit: "{document}",
            description: "Validated PDF and DOCX uploads successfully stored.");
        meter.CreateObservableGauge(
            "jobtracker.imports.active", () => activeImports.Count, unit: "{import}",
            description: "CSV import operations in progress on this API instance when metrics are collected.");
    }

    public void ApplicationCreated() => applicationsCreated.Add(1);

    public void ApplicationsImported(int count) => applicationsImported.Add(count);

    public void StatusChanged(ApplicationStatus status) =>
        statusChanges.Add(1, new KeyValuePair<string, object?>("status", status.ToString()));

    public void InterviewScheduled(InterviewType type) =>
        interviewsScheduled.Add(1, new KeyValuePair<string, object?>("type", type.ToString()));

    public void DocumentUploaded() => documentsUploaded.Add(1);

    internal void RecordInitialValues()
    {
        applicationsCreated.Add(0);
        applicationsImported.Add(0);
        documentsUploaded.Add(0);
        foreach (var status in Enum.GetValues<ApplicationStatus>())
        {
            statusChanges.Add(0, new KeyValuePair<string, object?>("status", status.ToString()));
        }

        foreach (var type in Enum.GetValues<InterviewType>())
        {
            interviewsScheduled.Add(0, new KeyValuePair<string, object?>("type", type.ToString()));
        }
    }
}
