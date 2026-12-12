using JobTracker.Data;

namespace JobTracker.Models;

public sealed class ApplicationDocument
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;
    public string FileName { get; set; } = string.Empty;
    public int SizeBytes { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTime UploadedAt { get; set; }
    public int? ApplicationId { get; set; }
    public JobApplication? Application { get; set; }
}
