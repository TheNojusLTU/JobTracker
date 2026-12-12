using System.Linq.Expressions;
using JobTracker.Api;
using JobTracker.Data;
using JobTracker.Models;
using JobTracker.Monitoring;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace JobTracker.Services;

public sealed class DocumentService(ApplicationDbContext dbContext, JobTrackerMetrics metrics) : IDocumentService
{
    private static readonly Expression<Func<ApplicationDocument, DocumentResponse>> Project = document => new(
        document.Id, document.FileName, document.SizeBytes, document.UploadedAt, document.ApplicationId,
        document.Application == null ? null : document.Application.CompanyName,
        document.Application == null ? null : document.Application.JobTitle);

    public async Task<IReadOnlyList<DocumentResponse>> ListAsync(string userId, CancellationToken cancellationToken) =>
        await OwnedBy(userId)
            .OrderByDescending(document => document.UploadedAt)
            .ThenByDescending(document => document.Id)
            .Select(Project)
            .ToListAsync(cancellationToken);

    public async Task<DocumentResponse?> UploadAsync(
        string userId, int? applicationId, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        var application = await FindApplicationAsync(applicationId, userId, cancellationToken);
        if (applicationId.HasValue && application is null)
        {
            return null;
        }

        var document = new ApplicationDocument
        {
            UserId = userId,
            FileName = fileName,
            SizeBytes = content.Length,
            Content = content,
            UploadedAt = DateTime.UtcNow,
            ApplicationId = applicationId,
            Application = application
        };
        dbContext.Documents.Add(document);
        var uploaded = await SaveAttachmentAsync(document, cancellationToken);
        if (uploaded is not null)
        {
            metrics.DocumentUploaded();
        }

        return uploaded;
    }

    public async Task<DocumentResponse?> SetAttachmentAsync(
        int id, string userId, int? applicationId, CancellationToken cancellationToken)
    {
        var document = await OwnedBy(userId).SingleOrDefaultAsync(document => document.Id == id, cancellationToken);
        if (document is null)
        {
            return null;
        }

        var application = await FindApplicationAsync(applicationId, userId, cancellationToken);
        if (applicationId.HasValue && application is null)
        {
            return null;
        }

        document.ApplicationId = applicationId;
        document.Application = application;
        return await SaveAttachmentAsync(document, cancellationToken);
    }

    public Task<DocumentDownload?> GetDownloadAsync(int id, string userId, CancellationToken cancellationToken) =>
        OwnedBy(userId)
            .Where(document => document.Id == id)
            .Select(document => new DocumentDownload(document.FileName, document.Content))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<bool> DeleteAsync(int id, string userId, CancellationToken cancellationToken)
    {
        var document = await OwnedBy(userId).SingleOrDefaultAsync(document => document.Id == id, cancellationToken);
        if (document is null)
        {
            return false;
        }

        dbContext.Documents.Remove(document);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private IQueryable<ApplicationDocument> OwnedBy(string userId) =>
        dbContext.Documents.Where(document => document.UserId == userId);

    private Task<JobApplication?> FindApplicationAsync(int? id, string userId, CancellationToken cancellationToken) =>
        id is null ? Task.FromResult<JobApplication?>(null) : dbContext.JobApplications.SingleOrDefaultAsync(
            application => application.Id == id && application.UserId == userId, cancellationToken);

    private async Task<DocumentResponse?> SaveAttachmentAsync(
        ApplicationDocument document, CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return null;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: ApplicationDbContext.DocumentApplicationConstraint
        })
        {
            // The application was deleted after we checked ownership.
            return null;
        }

        return new DocumentResponse(document.Id, document.FileName, document.SizeBytes, document.UploadedAt,
            document.ApplicationId, document.Application?.CompanyName, document.Application?.JobTitle);
    }
}
