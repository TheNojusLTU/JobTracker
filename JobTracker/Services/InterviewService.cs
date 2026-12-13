using System.Linq.Expressions;
using JobTracker.Api;
using JobTracker.Data;
using JobTracker.Models;
using JobTracker.Monitoring;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace JobTracker.Services;

public sealed class InterviewService(ApplicationDbContext dbContext, JobTrackerMetrics metrics) : IInterviewService
{
    private static readonly Expression<Func<Interview, InterviewResponse>> Project = interview => new(
        interview.Id, interview.ApplicationId, interview.Application.CompanyName, interview.Application.JobTitle,
        interview.StartsAt, interview.Type, interview.Location, interview.MeetingLink, interview.Interviewer, interview.Notes);
    private static readonly Func<Interview, InterviewResponse> Map = Project.Compile();

    public async Task<IReadOnlyList<InterviewResponse>> ListAsync(
        string userId, int? applicationId, bool upcoming, CancellationToken cancellationToken, int? limit = null)
    {
        var query = OwnedBy(userId);
        if (applicationId is { } id)
        {
            query = query.Where(interview => interview.ApplicationId == id);
        }

        if (upcoming)
        {
            var now = DateTimeOffset.UtcNow;
            query = query.Where(interview => interview.StartsAt >= now);
        }

        var summaries = query.OrderBy(interview => interview.StartsAt).ThenBy(interview => interview.Id).Select(Project);
        if (limit is { } count)
        {
            summaries = summaries.Take(count);
        }

        return await summaries.ToListAsync(cancellationToken);
    }

    public Task<InterviewResponse?> GetAsync(int id, string userId, CancellationToken cancellationToken) =>
        OwnedBy(userId).Where(interview => interview.Id == id).Select(Project).SingleOrDefaultAsync(cancellationToken);

    public async Task<InterviewResponse?> CreateAsync(
        int applicationId, string userId, InterviewRequest request, CancellationToken cancellationToken)
    {
        var application = await dbContext.JobApplications.SingleOrDefaultAsync(
            application => application.Id == applicationId && application.UserId == userId, cancellationToken);
        if (application is null)
        {
            return null;
        }

        var interview = new Interview { Application = application, ApplicationId = application.Id };
        request.ApplyTo(interview);
        dbContext.Interviews.Add(interview);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: ApplicationDbContext.InterviewApplicationConstraint
        })
        {
            // The application was deleted after we checked ownership.
            return null;
        }

        metrics.InterviewScheduled(interview.Type);
        return Map(interview);
    }

    public async Task<InterviewResponse?> UpdateAsync(
        int id, string userId, InterviewRequest request, CancellationToken cancellationToken)
    {
        var interview = await OwnedBy(userId).Include(interview => interview.Application)
            .SingleOrDefaultAsync(interview => interview.Id == id, cancellationToken);
        if (interview is null)
        {
            return null;
        }

        request.ApplyTo(interview);
        return await SaveExistingAsync(cancellationToken) ? Map(interview) : null;
    }

    public async Task<bool> DeleteAsync(int id, string userId, CancellationToken cancellationToken)
    {
        var interview = await OwnedBy(userId).SingleOrDefaultAsync(interview => interview.Id == id, cancellationToken);
        if (interview is null)
        {
            return false;
        }

        dbContext.Interviews.Remove(interview);
        return await SaveExistingAsync(cancellationToken);
    }

    private IQueryable<Interview> OwnedBy(string userId) =>
        dbContext.Interviews.Where(interview => interview.Application.UserId == userId);

    private async Task<bool> SaveExistingAsync(CancellationToken cancellationToken)
    {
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

}
