using System.ComponentModel.DataAnnotations;
using JobTracker.Models;

namespace JobTracker.Api;

public sealed record CreateApplicationNoteRequest(
    [Required, StringLength(ApplicationTimelineEntry.NoteLengthLimit)] string Note);

public sealed record ApplicationTimelineEntryResponse(
    int Id, DateTimeOffset RecordedAt, string? Note, ApplicationStatus? PreviousStatus, ApplicationStatus? NewStatus)
{
    internal static ApplicationTimelineEntryResponse From(ApplicationTimelineEntry entry) =>
        new(entry.Id, entry.RecordedAt, entry.Note, entry.PreviousStatus, entry.NewStatus);
}

public sealed record ApplicationTimelineResponse(
    string? Notes, IReadOnlyList<ApplicationTimelineEntryResponse> Entries);
