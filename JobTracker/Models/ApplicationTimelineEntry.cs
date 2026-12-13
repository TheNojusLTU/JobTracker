namespace JobTracker.Models;

public sealed class ApplicationTimelineEntry
{
    public const int NoteLengthLimit = 5000;

    public int Id { get; set; }

    public int ApplicationId { get; set; }

    public JobApplication Application { get; set; } = null!;

    public DateTimeOffset RecordedAt { get; set; }

    public string? Note { get; set; }

    public ApplicationStatus? PreviousStatus { get; set; }

    public ApplicationStatus? NewStatus { get; set; }
}
