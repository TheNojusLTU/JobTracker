using System.Text.Json.Serialization;

namespace JobTracker.Api;

public sealed record DocumentResponse(
    int Id,
    string FileName,
    int SizeBytes,
    DateTime UploadedAt,
    int? ApplicationId,
    string? CompanyName,
    string? JobTitle);

public sealed record DocumentAttachmentRequest([property: JsonRequired] int? ApplicationId);
