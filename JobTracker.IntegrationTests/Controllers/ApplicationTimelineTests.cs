using System.Net;
using System.Net.Http.Json;
using JobTracker.Api;
using JobTracker.Data;
using JobTracker.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JobTracker.IntegrationTests.Controllers;

[Collection(PostgresFactory.CollectionName)]
public class ApplicationTimelineTests
{
    [PostgresFact]
    public async Task Owner_CanReadDatedNotesAndStatusHistory_AndDeletingApplicationRemovesEntries()
    {
        var connectionString = Environment.GetEnvironmentVariable("JOBTRACKER_TEST_POSTGRES");
        Assert.False(string.IsNullOrWhiteSpace(connectionString));
        await using var postgres = new PostgresFactory(connectionString);
        var (owner, _) = await postgres.CreateUserClientAsync();
        var (other, _) = await postgres.CreateUserClientAsync();
        var request = new ApplicationRequest("Acme", "Developer", null, null, null,
            new DateTime(2026, 12, 1), ApplicationStatus.Applied, "Keep this original note.");
        var firstCheck = DateTimeOffset.UtcNow;
        using var created = await owner.SendWithCsrfAsync(HttpMethod.Post, "/api/applications", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var application = await created.ReadAsAsync<ApplicationResponse>();
        var url = $"/api/applications/{application.Id}";
        var timelineUrl = $"{url}/timeline";
        var notesUrl = $"{timelineUrl}/notes";

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(timelineUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.SendWithCsrfAsync(HttpMethod.Post, notesUrl, new { note = "Foreign note" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.SendWithCsrfAsync(HttpMethod.Post, notesUrl, new { note = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.PostAsJsonAsync(notesUrl, new { note = "Missing CSRF token" })).StatusCode);

        foreach (var note in new[] { " Recruiter called ", "Sent follow-up email" })
        {
            using var response = await owner.SendWithCsrfAsync(HttpMethod.Post, notesUrl, new { note });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        foreach (var status in new[] { ApplicationStatus.Interview, ApplicationStatus.Interview, ApplicationStatus.Offer })
        {
            using var response = await owner.SendWithCsrfAsync(HttpMethod.Put, url, request with { Status = status });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var timeline = await owner.GetFromJsonAsync<ApplicationTimelineResponse>(timelineUrl, TestClientExtensions.Json);
        Assert.NotNull(timeline);
        Assert.Equal(request.Notes, timeline.Notes);
        Assert.Collection(timeline.Entries,
            entry => AssertStatusChange(entry, ApplicationStatus.Interview, ApplicationStatus.Offer),
            entry => AssertStatusChange(entry, ApplicationStatus.Applied, ApplicationStatus.Interview),
            entry => Assert.Equal("Sent follow-up email", entry.Note),
            entry => Assert.Equal("Recruiter called", entry.Note),
            entry => AssertStatusChange(entry, null, ApplicationStatus.Applied));
        Assert.All(timeline.Entries, entry => Assert.InRange(entry.RecordedAt, firstCheck.AddSeconds(-1), DateTimeOffset.UtcNow));

        using var deleted = await owner.SendWithCsrfAsync(HttpMethod.Delete, url);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await using var scope = postgres.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.ApplicationTimelineEntries.AnyAsync(entry => entry.ApplicationId == application.Id));
    }

    private static void AssertStatusChange(
        ApplicationTimelineEntryResponse entry, ApplicationStatus? previous, ApplicationStatus current)
    {
        Assert.Null(entry.Note);
        Assert.Equal(previous, entry.PreviousStatus);
        Assert.Equal(current, entry.NewStatus);
    }
}
