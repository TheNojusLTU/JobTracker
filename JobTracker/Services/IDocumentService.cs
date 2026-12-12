using JobTracker.Api;

namespace JobTracker.Services;

public interface IDocumentService
{
    Task<IReadOnlyList<DocumentResponse>> ListAsync(string userId, CancellationToken cancellationToken);

    Task<DocumentResponse?> UploadAsync(
        string userId, int? applicationId, string fileName, byte[] content, CancellationToken cancellationToken);

    Task<DocumentResponse?> SetAttachmentAsync(
        int id, string userId, int? applicationId, CancellationToken cancellationToken);

    Task<DocumentDownload?> GetDownloadAsync(int id, string userId, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(int id, string userId, CancellationToken cancellationToken);
}

public sealed record DocumentDownload(string FileName, byte[] Content);
