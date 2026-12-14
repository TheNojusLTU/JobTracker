using System.Net;
using System.Net.Http.Json;
using System.Text;
using JobTracker.Api;
using JobTracker.Models;

namespace JobTracker.IntegrationTests.Controllers;

public class ApplicationTimelineStartTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    [Fact]
    public async Task CreatedApplication_StartsTimelineWithItsStatus()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new ApplicationRequest("Acme", "Developer", null, null, null, new DateTime(2026, 12, 1), ApplicationStatus.Applied));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var application = await response.ReadAsAsync<ApplicationResponse>();

        var entry = Assert.Single(await TimelineAsync(client, application.Id));

        Assert.Null(entry.PreviousStatus);
        Assert.Equal(ApplicationStatus.Applied, entry.NewStatus);
        Assert.Null(entry.Note);
    }

    [Fact]
    public async Task ImportedApplications_StartTimelineWithTheirStatus()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var csv = """
            CompanyName,JobTitle,Location,Salary,JobUrl,ApplicationDate,Status,Notes
            Acme,Developer,,,,2026-11-01,Interview,
            Globex,Tester,,,,2026-11-02,Saved,
            """;
        var import = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import",
            new StringContent(csv, Encoding.UTF8, "text/csv"));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var page = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>("/api/applications", TestClientExtensions.Json);

        foreach (var application in page!.Items)
        {
            var entry = Assert.Single(await TimelineAsync(client, application.Id));
            Assert.Null(entry.PreviousStatus);
            Assert.Equal(application.Status, entry.NewStatus);
        }

        Assert.Equal(2, page.Items.Count);
    }

    private static async Task<IReadOnlyList<ApplicationTimelineEntryResponse>> TimelineAsync(HttpClient client, int applicationId)
    {
        var timeline = await client.GetFromJsonAsync<ApplicationTimelineResponse>(
            $"/api/applications/{applicationId}/timeline", TestClientExtensions.Json);
        return timeline!.Entries;
    }
}
