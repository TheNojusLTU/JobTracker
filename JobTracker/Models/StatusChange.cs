namespace JobTracker.Models;

public sealed class StatusChange
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public JobApplication Application { get; set; } = null!;
    public ApplicationStatus Status { get; set; }
    public DateTime ChangedAt { get; set; }
}
