using System.Net;
using JobTracker.Api;
using JobTracker.Models;

namespace JobTracker.IntegrationTests.Controllers;

public class ApplicationStatusHistoryTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    [Fact]
    public async Task History_ListsEachStatusChangeOldestFirst()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var created = await SendAsync(client, HttpMethod.Post, "/api/applications", null, HttpStatusCode.Created);
        var url = $"/api/applications/{created.Id}";

        await SendAsync(client, HttpMethod.Put, url, ApplicationStatus.Applied, HttpStatusCode.OK);
        // saving again with the same status is not a change
        await SendAsync(client, HttpMethod.Put, url, ApplicationStatus.Applied, HttpStatusCode.OK);
        await SendAsync(client, HttpMethod.Put, url, ApplicationStatus.Interview, HttpStatusCode.OK);

        var response = await client.GetAsync($"{url}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var history = await response.ReadAsAsync<List<StatusChangeResponse>>();
        Assert.Equal(
            [ApplicationStatus.Saved, ApplicationStatus.Applied, ApplicationStatus.Interview],
            history.Select(change => change.Status));
        Assert.True(history.Zip(history.Skip(1)).All(pair => pair.First.ChangedAt <= pair.Second.ChangedAt));
    }

    [Fact]
    public async Task History_IsOnlyVisibleToOwner()
    {
        var (owner, _) = await factory.CreateUserClientAsync();
        var (other, _) = await factory.CreateUserClientAsync();
        var created = await SendAsync(owner, HttpMethod.Post, "/api/applications", null, HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/applications/{created.Id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/applications/999999/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.CreateClient().GetAsync($"/api/applications/{created.Id}/history")).StatusCode);
    }

    private static async Task<ApplicationResponse> SendAsync(
        HttpClient client, HttpMethod method, string url, ApplicationStatus? status, HttpStatusCode expected)
    {
        var body = new ApplicationRequest("Acme", "Backend Developer", null, null, null, new DateTime(2026, 10, 1), status);
        var response = await client.SendWithCsrfAsync(method, url, body);
        Assert.Equal(expected, response.StatusCode);
        return await response.ReadAsAsync<ApplicationResponse>();
    }
}
