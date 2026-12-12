using System.Net;
using System.Net.Http.Json;
using JobTracker.Api;
using JobTracker.Models;

namespace JobTracker.IntegrationTests.Controllers;

[Collection(PostgresFactory.CollectionName)]
public class InterviewsControllerTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    [Fact]
    public async Task Owner_CanAddReadEditAndDeleteInterviewWithoutChangingApplicationStatus()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var application = await CreateApplicationAsync(client);
        var start = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(2));
        var request = new InterviewRequest(start, InterviewType.Video, null,
            " https://example.com/meet ", " Sam ", " Bring portfolio ");

        var created = await AddInterviewAsync(client, application.Id, request);
        Assert.Equal(application.Id, created.ApplicationId);
        Assert.Equal(application.CompanyName, created.CompanyName);
        Assert.Equal(application.JobTitle, created.JobTitle);
        Assert.Equal(start, created.StartsAt);
        Assert.Equal(TimeSpan.Zero, created.StartsAt.Offset);
        Assert.Equal(InterviewType.Video, created.Type);
        Assert.Equal("https://example.com/meet", created.MeetingLink);
        Assert.Equal("Sam", created.Interviewer);
        Assert.Equal("Bring portfolio", created.Notes);

        var updated = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/interviews/{created.Id}", request with
        {
            StartsAt = start.AddHours(1),
            Type = InterviewType.InPerson,
            MeetingLink = null,
            Location = "HQ"
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var stored = await client.GetFromJsonAsync<InterviewResponse>($"/api/interviews/{created.Id}", TestClientExtensions.Json);
        Assert.NotNull(stored);
        Assert.Equal(start.AddHours(1), stored.StartsAt);
        Assert.Equal(InterviewType.InPerson, stored.Type);
        Assert.Equal("HQ", stored.Location);
        Assert.Null(stored.MeetingLink);

        var parent = await client.GetFromJsonAsync<ApplicationResponse>($"/api/applications/{application.Id}", TestClientExtensions.Json);
        Assert.Equal(ApplicationStatus.Saved, parent!.Status);

        var delete = await client.SendWithCsrfAsync(HttpMethod.Delete, $"/api/interviews/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/interviews/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task OnlyOwnersCanAccessInterviewsAndWritesRequireCsrf()
    {
        var (owner, _) = await factory.CreateUserClientAsync();
        var (other, _) = await factory.CreateUserClientAsync();
        var application = await CreateApplicationAsync(owner);
        var request = Request(DateTimeOffset.UtcNow.AddDays(1));
        var interview = await AddInterviewAsync(owner, application.Id, request);
        var url = $"/api/interviews/{interview.Id}";
        var createUrl = $"/api/applications/{application.Id}/interviews";

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/interviews")).StatusCode);
        Assert.Empty(await ListAsync(other, $"?applicationId={application.Id}&upcoming=false"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendWithCsrfAsync(HttpMethod.Post, createUrl, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendWithCsrfAsync(HttpMethod.Put, url, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendWithCsrfAsync(HttpMethod.Delete, url)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(createUrl, request, TestClientExtensions.Json)).StatusCode);
    }

    [Fact]
    public async Task CreateInterview_RejectsMissingDetailsAndInvalidTypeOrMeetingLink()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var application = await CreateApplicationAsync(client);
        var url = $"/api/applications/{application.Id}/interviews";
        var request = Request(DateTimeOffset.UtcNow.AddDays(1));

        var missing = await client.SendWithCsrfAsync(HttpMethod.Post, url, new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(2, (await missing.ReadErrorsAsync()).Count);

        var invalidType = await client.SendWithCsrfAsync(HttpMethod.Post, url, request with { Type = (InterviewType)99 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidType.StatusCode);

        var invalidLink = await client.SendWithCsrfAsync(HttpMethod.Post, url, request with { MeetingLink = "mailto:recruiter@example.com" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidLink.StatusCode);
        Assert.Single(await invalidLink.ReadErrorsAsync());
        Assert.Empty(await ListAsync(client, "?upcoming=false"));
    }

    [PostgresFact]
    public async Task UpcomingIsSortedAndScopedByApplication_AndDeletingApplicationRemovesItsInterviews()
    {
        var connectionString = Environment.GetEnvironmentVariable("JOBTRACKER_TEST_POSTGRES");
        Assert.False(string.IsNullOrWhiteSpace(connectionString), "JOBTRACKER_TEST_POSTGRES is required for PostgreSQL tests.");
        await using var postgres = new PostgresFactory(connectionString);
        var (client, _) = await postgres.CreateUserClientAsync();
        var (other, _) = await postgres.CreateUserClientAsync();
        var application = await CreateApplicationAsync(client);
        var secondApplication = await CreateApplicationAsync(client);
        var otherApplication = await CreateApplicationAsync(other);
        var now = DateTimeOffset.UtcNow;
        var late = await AddInterviewAsync(client, application.Id, Request(now.AddDays(3)));
        var first = await AddInterviewAsync(client, secondApplication.Id, Request(now.AddDays(1)));
        var past = await AddInterviewAsync(client, application.Id, Request(now.AddDays(-1)));
        await AddInterviewAsync(other, otherApplication.Id, Request(now.AddDays(2)));

        Assert.Equal([first.Id, late.Id], (await ListAsync(client)).Select(interview => interview.Id));
        Assert.Equal(first.Id, Assert.Single(await ListAsync(client, "?limit=1")).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/interviews?limit=0")).StatusCode);
        Assert.Equal([late.Id], (await ListAsync(client, $"?applicationId={application.Id}")).Select(interview => interview.Id));
        Assert.Equal([past.Id, late.Id], (await ListAsync(client, $"?applicationId={application.Id}&upcoming=false")).Select(interview => interview.Id));

        var delete = await client.SendWithCsrfAsync(HttpMethod.Delete, $"/api/applications/{application.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/interviews/{late.Id}")).StatusCode);
        Assert.Equal(first.Id, Assert.Single(await ListAsync(client, "?upcoming=false")).Id);
    }

    private static InterviewRequest Request(DateTimeOffset start) => new(start, InterviewType.Phone, null, null, null, null);

    private static async Task<ApplicationResponse> CreateApplicationAsync(HttpClient client)
    {
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new { companyName = "Acme", jobTitle = "Developer", applicationDate = "2026-12-01" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsAsync<ApplicationResponse>();
    }

    private static async Task<InterviewResponse> AddInterviewAsync(HttpClient client, int applicationId, InterviewRequest request)
    {
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, $"/api/applications/{applicationId}/interviews", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadAsAsync<InterviewResponse>();
        Assert.Equal($"/api/interviews/{created.Id}", response.Headers.Location?.AbsolutePath);
        return created;
    }

    private static async Task<InterviewResponse[]> ListAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<InterviewResponse[]>("/api/interviews" + query, TestClientExtensions.Json))!;
}
