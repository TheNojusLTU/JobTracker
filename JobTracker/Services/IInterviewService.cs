using JobTracker.Api;

namespace JobTracker.Services;

public interface IInterviewService
{
    Task<IReadOnlyList<InterviewResponse>> ListAsync(
        string userId, int? applicationId, bool upcoming, CancellationToken cancellationToken);

    Task<InterviewResponse?> GetAsync(int id, string userId, CancellationToken cancellationToken);

    Task<InterviewResponse?> CreateAsync(
        int applicationId, string userId, InterviewRequest request, CancellationToken cancellationToken);

    Task<InterviewResponse?> UpdateAsync(
        int id, string userId, InterviewRequest request, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(int id, string userId, CancellationToken cancellationToken);
}
