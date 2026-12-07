using System.ComponentModel.DataAnnotations;

namespace JobTracker.Models;

public sealed class Interview
{
    public const int LocationLimit = 200;
    public const int LinkLimit = 2048;
    public const int InterviewerLimit = 200;
    public const int NotesLimit = 5000;

    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public JobApplication Application { get; set; } = null!;
    public DateTimeOffset StartsAt { get; set; }
    public InterviewType Type { get; set; }
    [MaxLength(LocationLimit)] public string? Location { get; set; }
    [MaxLength(LinkLimit)] public string? MeetingLink { get; set; }
    [MaxLength(InterviewerLimit)] public string? Interviewer { get; set; }
    [MaxLength(NotesLimit)] public string? Notes { get; set; }
}
