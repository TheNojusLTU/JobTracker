using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using JobTracker.Api;
using JobTracker.Auth;
using JobTracker.Models;
using JobTracker.Services;
using Microsoft.Extensions.DependencyInjection;

namespace JobTracker.IntegrationTests.Controllers;

public class ApplicationsControllerTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    private static object NewApplication(
        string company = "Acme",
        string title = "Backend Developer",
        string? location = "Vilnius",
        string date = "2026-10-01",
        ApplicationStatus? status = null) =>
        new { companyName = company, jobTitle = title, location, salary = 2500m, jobUrl = "https://acme.lt/jobs/1", applicationDate = date, status, notes = "  " };

    private static async Task<ApplicationResponse> CreateAsync(HttpClient client, object body)
    {
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsAsync<ApplicationResponse>();
    }

    private static async Task<PagedResponse<string>> ReadCompanyPageAsync(HttpClient client, string query)
    {
        var page = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>(
            "/api/applications" + query, TestClientExtensions.Json);
        return page!.Map(application => application.CompanyName);
    }

    [Fact]
    public async Task List_WhenAnonymous_Returns401()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/applications");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Statistics_WhenAnonymous_Returns401()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/applications/statistics");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Statistics_CountsOnlyOwnedApplications_AndIncludesEveryStatus()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var (otherClient, _) = await factory.CreateUserClientAsync();
        await CreateAsync(otherClient, NewApplication(status: ApplicationStatus.Offer));

        async Task<ApplicationStatisticsResponse> LoadStatisticsAsync() =>
            (await client.GetFromJsonAsync<ApplicationStatisticsResponse>(
                "/api/applications/statistics?status=Saved&page=1&pageSize=1", TestClientExtensions.Json))!;

        var empty = await LoadStatisticsAsync();
        Assert.Equal(0, empty.TotalCount);
        Assert.Equal(Enum.GetValues<ApplicationStatus>().Length, empty.ByStatus.Count);
        Assert.All(empty.ByStatus.Values, count => Assert.Equal(0, count));
        Assert.Empty(empty.ByMonth);
        Assert.Null(empty.ApplicationToInterviewRate);
        Assert.Null(empty.InterviewToOfferRate);

        var first = await CreateAsync(client, NewApplication(status: ApplicationStatus.Applied));
        await CreateAsync(client, NewApplication(status: ApplicationStatus.Applied));
        await CreateAsync(client, NewApplication(status: ApplicationStatus.Interview));

        var populated = await LoadStatisticsAsync();
        Assert.Equal(3, populated.TotalCount);
        Assert.Equal(2, populated.ByStatus[ApplicationStatus.Applied]);
        Assert.Equal(1, populated.ByStatus[ApplicationStatus.Interview]);
        Assert.Equal(0, populated.ByStatus[ApplicationStatus.Offer]);

        var update = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/applications/{first.Id}",
            NewApplication(status: ApplicationStatus.Offer));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var updated = await LoadStatisticsAsync();
        Assert.Equal(3, updated.TotalCount);
        Assert.Equal(1, updated.ByStatus[ApplicationStatus.Applied]);
        Assert.Equal(1, updated.ByStatus[ApplicationStatus.Offer]);
    }

    [Fact]
    public async Task Statistics_GroupsMonthsAndPreservesRecordedMilestonesAfterStatusChanges()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var interviewed = await CreateAsync(client, NewApplication(date: "2025-12-30", status: ApplicationStatus.Interview));
        foreach (var status in new[] { ApplicationStatus.Offer, ApplicationStatus.Rejected })
        {
            var update = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/applications/{interviewed.Id}",
                NewApplication(date: "2025-12-30", status: status));
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        var import = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", new StringContent("""
            CompanyName,JobTitle,Location,Salary,JobUrl,ApplicationDate,Status,Notes
            Acme,Dev,,,,2026-01-02,Interview,
            Globex,Dev,,,,2026-01-03,Offer,
            """, Encoding.UTF8, "text/csv"));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        await CreateAsync(client, NewApplication(date: "2026-01-04", status: ApplicationStatus.Saved));

        var summary = await client.GetFromJsonAsync<ApplicationStatisticsResponse>(
            "/api/applications/statistics", TestClientExtensions.Json);

        Assert.NotNull(summary);
        Assert.Equal(new[] { new MonthlyApplicationCount(2026, 1, 3), new MonthlyApplicationCount(2025, 12, 1) }, summary.ByMonth);
        Assert.Equal(1, summary.ByStatus[ApplicationStatus.Interview]);
        Assert.Equal(1, summary.ByStatus[ApplicationStatus.Offer]);
        Assert.Equal(2, summary.InterviewCount);
        Assert.Equal(2, summary.OfferCount);
        Assert.Equal(0.5m, summary.ApplicationToInterviewRate);
        Assert.Equal(0.5m, summary.InterviewToOfferRate);
    }

    [Fact]
    public async Task Create_WithValidBody_ReturnsCreatedApplication()
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            NewApplication(company: "  Acme  ", date: "2026-10-01T15:30:00"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadAsAsync<ApplicationResponse>();
        Assert.Equal($"/api/applications/{created.Id}", response.Headers.Location?.ToString());
        Assert.Equal("Acme", created.CompanyName);
        Assert.Equal(ApplicationStatus.Saved, created.Status);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Saved", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(new DateTime(2026, 10, 1), created.ApplicationDate.Date);
        Assert.Null(created.Notes);

        var loaded = await client.GetFromJsonAsync<ApplicationResponse>($"/api/applications/{created.Id}", TestClientExtensions.Json);
        Assert.Equal(created.Id, loaded!.Id);
        Assert.Equal(created.CompanyName, loaded.CompanyName);
    }

    [Fact]
    public async Task Create_WithInvalidBody_ReturnsEveryError()
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new { companyName = " ", jobTitle = "", salary = -1, jobUrl = "ftp://acme.lt", location = new string('x', 201), notes = new string('x', 5001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await response.ReadErrorsAsync();
        Assert.Equal(
            ["CompanyName", "JobTitle", "Location", "Salary", "JobUrl", "ApplicationDate", "Notes"],
            errors.Keys);
    }

    [Fact]
    public async Task Create_WithBrokenJson_Returns400()
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new StringContent("{ not json", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task Create_WithoutAnApplicationObject_Returns400(string body)
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("?from=not-a-date")]
    [InlineData("?page=abc")]
    [InlineData("?status=Unknown")]
    [InlineData("?newestFirst=unknown")]
    [InlineData("?priority=unknown")]
    public async Task List_WithMalformedQuery_Returns400(string query)
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.GetAsync("/api/applications" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("validation")]
    [InlineData("binding")]
    [InlineData("csrf")]
    [InlineData("missing")]
    public async Task Errors_IncludeProblemDetailsWithRequestPathAndTraceId(string scenario)
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var response = scenario switch
        {
            "validation" => await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications", new { }),
            "binding" => await client.GetAsync("/api/applications?page=invalid"),
            "csrf" => await client.DeleteAsync("/api/applications/999999"),
            _ => await client.GetAsync("/api/applications/999999")
        };

        Assert.Equal(scenario == "missing" ? HttpStatusCode.NotFound : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(response.RequestMessage!.RequestUri!.AbsolutePath,
            document.RootElement.GetProperty("instance").GetString());
        Assert.False(string.IsNullOrEmpty(document.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Writes_WithoutCsrfToken_Return400()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(client, NewApplication());

        var post = await client.PostAsJsonAsync("/api/applications", NewApplication(), TestClientExtensions.Json);
        var put = await client.PutAsJsonAsync($"/api/applications/{created.Id}", NewApplication(status: ApplicationStatus.Applied), TestClientExtensions.Json);
        var delete = await client.DeleteAsync($"/api/applications/{created.Id}");

        Assert.All([post, put, delete], response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Equal("Invalid CSRF token.", await delete.ReadTitleAsync());
    }

    [Fact]
    public async Task Update_WithValidBody_ChangesApplication()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(client, NewApplication());

        var response = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/applications/{created.Id}",
            NewApplication(company: "Globex", location: null, status: ApplicationStatus.Interview));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadAsAsync<ApplicationResponse>();
        Assert.Equal(created.Id, updated.Id);
        Assert.Equal("Globex", updated.CompanyName);
        Assert.Null(updated.Location);
        Assert.Equal(ApplicationStatus.Interview, updated.Status);
    }

    [Fact]
    public async Task Update_WithoutStatus_Returns400()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(client, NewApplication(status: ApplicationStatus.Offer));

        var response = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/applications/{created.Id}", NewApplication());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Status"], (await response.ReadErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Flags_CanBeSetAndClearedIndependently_AndSurviveEdits()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(client, NewApplication());
        var applicationUrl = $"/api/applications/{created.Id}";
        var flagsUrl = applicationUrl + "/flags";
        Assert.False(created.IsFavorite);
        Assert.False(created.IsPriority);

        var favorite = await client.SendWithCsrfAsync(HttpMethod.Patch, flagsUrl, new { isFavorite = true });
        Assert.Equal(HttpStatusCode.NoContent, favorite.StatusCode);
        var favorited = await client.GetFromJsonAsync<ApplicationResponse>(applicationUrl, TestClientExtensions.Json);
        Assert.True(favorited!.IsFavorite);
        Assert.False(favorited.IsPriority);

        var priority = await client.SendWithCsrfAsync(HttpMethod.Patch, flagsUrl, new { isPriority = true });
        Assert.Equal(HttpStatusCode.NoContent, priority.StatusCode);
        var edit = await client.SendWithCsrfAsync(HttpMethod.Put, applicationUrl, NewApplication(status: ApplicationStatus.Applied));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var edited = await edit.ReadAsAsync<ApplicationResponse>();
        Assert.True(edited.IsFavorite);
        Assert.True(edited.IsPriority);

        var removeFavorite = await client.SendWithCsrfAsync(HttpMethod.Patch, flagsUrl, new { isFavorite = false });
        Assert.Equal(HttpStatusCode.NoContent, removeFavorite.StatusCode);
        var afterRemoval = await client.GetFromJsonAsync<ApplicationResponse>(applicationUrl, TestClientExtensions.Json);
        Assert.False(afterRemoval!.IsFavorite);
        Assert.True(afterRemoval.IsPriority);

        var removePriority = await client.SendWithCsrfAsync(HttpMethod.Patch, flagsUrl, new { isPriority = false });
        Assert.Equal(HttpStatusCode.NoContent, removePriority.StatusCode);
        var cleared = await client.GetFromJsonAsync<ApplicationResponse>(applicationUrl, TestClientExtensions.Json);
        Assert.False(cleared!.IsPriority);
    }

    [Fact]
    public async Task Flags_RequireOwnershipCsrfAndAtLeastOneValue()
    {
        var (owner, _) = await factory.CreateUserClientAsync();
        var (otherUser, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(owner, NewApplication());
        var flagsUrl = $"/api/applications/{created.Id}/flags";

        var other = await otherUser.SendWithCsrfAsync(HttpMethod.Patch, flagsUrl, new { isFavorite = true });
        var noCsrf = await owner.PatchAsJsonAsync(flagsUrl, new { isFavorite = true });
        var empty = await owner.SendWithCsrfAsync(HttpMethod.Patch, flagsUrl, new { });
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("flags", (await empty.ReadErrorsAsync()).Keys);
    }

    [Fact]
    public async Task List_FiltersPriorityBeforePaginatingAndCombinesWithSearch()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var marked = await CreateAsync(client, NewApplication(company: "Acme London", date: "2026-10-01"));
        var unmarked = await CreateAsync(client, NewApplication(company: "Acme Dublin", date: "2026-10-02"));
        var anotherMarked = await CreateAsync(client, NewApplication(company: "Globex", date: "2026-10-03"));
        foreach (var id in new[] { marked.Id, anotherMarked.Id })
        {
            var patch = await client.SendWithCsrfAsync(HttpMethod.Patch, $"/api/applications/{id}/flags", new { isPriority = true });
            Assert.Equal(HttpStatusCode.NoContent, patch.StatusCode);
        }

        var priority = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>(
            "/api/applications?priority=true&search=acme&pageSize=1", TestClientExtensions.Json);
        var nonPriority = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>(
            "/api/applications?priority=false&pageSize=1", TestClientExtensions.Json);

        Assert.Equal(1, priority!.TotalCount);
        Assert.Equal(marked.Id, Assert.Single(priority.Items).Id);
        Assert.Equal(1, nonPriority!.TotalCount);
        Assert.Equal(unmarked.Id, Assert.Single(nonPriority.Items).Id);
    }

    [Fact]
    public async Task Delete_RemovesApplication()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(client, NewApplication());

        var response = await client.SendWithCsrfAsync(HttpMethod.Delete, $"/api/applications/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/applications/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task MissingApplication_Returns404()
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var put = await client.SendWithCsrfAsync(HttpMethod.Put, "/api/applications/999999", NewApplication(status: ApplicationStatus.Applied));
        var delete = await client.SendWithCsrfAsync(HttpMethod.Delete, "/api/applications/999999");

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
    }

    [Fact]
    public async Task OtherUsersApplication_Returns404AndStaysUnchanged()
    {
        var (owner, _) = await factory.CreateUserClientAsync();
        var (stranger, _) = await factory.CreateUserClientAsync();
        var created = await CreateAsync(owner, NewApplication());

        var get = await stranger.GetAsync($"/api/applications/{created.Id}");
        var put = await stranger.SendWithCsrfAsync(HttpMethod.Put, $"/api/applications/{created.Id}", NewApplication(company: "Hacked", status: ApplicationStatus.Rejected));
        var delete = await stranger.SendWithCsrfAsync(HttpMethod.Delete, $"/api/applications/{created.Id}");
        var list = await stranger.GetFromJsonAsync<PagedResponse<ApplicationResponse>>("/api/applications", TestClientExtensions.Json);

        Assert.All([get, put, delete], response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Empty(list!.Items);
        var stillThere = await owner.GetFromJsonAsync<ApplicationResponse>($"/api/applications/{created.Id}", TestClientExtensions.Json);
        Assert.Equal("Acme", stillThere!.CompanyName);
    }

    [Fact]
    public async Task List_AppliesSearchFiltersAndSorting()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        await CreateAsync(client, NewApplication(company: "Acme", title: "Backend Developer", location: "Vilnius", date: "2026-09-01", status: ApplicationStatus.Applied));
        await CreateAsync(client, NewApplication(company: "Globex", title: "Frontend Developer", location: "Kaunas", date: "2026-10-01", status: ApplicationStatus.Interview));
        await CreateAsync(client, NewApplication(company: "Initech", title: "QA Engineer", location: "Vilnius", date: "2026-11-01", status: ApplicationStatus.Applied));

        async Task<IReadOnlyList<string>> Companies(string query) => (await ReadCompanyPageAsync(client, query)).Items;

        Assert.Equal(["Initech", "Globex", "Acme"], await Companies(""));
        Assert.Equal(["Acme", "Globex", "Initech"], await Companies("?newestFirst=false"));
        Assert.Equal(["Globex", "Acme"], await Companies("?search=DEVELOPER"));
        Assert.Equal(["Initech", "Acme"], await Companies("?status=Applied"));
        Assert.Equal(["Initech", "Acme"], await Companies("?location=vilnius"));
        Assert.Equal(["Globex"], await Companies("?from=2026-09-15&to=2026-10-01"));
        Assert.Equal(["Acme"], await Companies("?search=acme&status=Applied&location=Vil&to=2026-10-31"));
    }

    [Fact]
    public async Task List_ReturnsRequestedPage()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        for (var day = 1; day <= 5; day++)
        {
            await CreateAsync(client, NewApplication(company: $"Company {day}", date: $"2026-10-0{day}"));
        }

        var page = await ReadCompanyPageAsync(client, "?page=3&pageSize=2");

        Assert.Equal(3, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(5, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
        Assert.Equal("Company 1", Assert.Single(page.Items));
    }

    [Theory]
    [InlineData("?page=0&pageSize=101&from=2026-10-02&to=2026-10-01", new[] { "page", "pageSize", "from" })]
    [InlineData("?page=2147483647&pageSize=100", new[] { "page" })]
    public async Task List_WithInvalidQuery_Returns400(string query, string[] expectedErrors)
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.GetAsync("/api/applications" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expectedErrors, (await response.ReadErrorsAsync()).Keys);
    }
    private const string Header = "CompanyName,JobTitle,Location,Salary,JobUrl,ApplicationDate,Status,Notes";

    private static StringContent Csv(string text) => new(text, Encoding.UTF8, "text/csv");

    private async Task<HttpResponseMessage> ImportAsync(string csv)
    {
        var (client, _) = await factory.CreateUserClientAsync();
        return await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));
    }

    [Fact]
    public async Task Import_WithValidRows_SavesThem()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var csv = $"""
            {Header}
            Acme,Backend Developer,Vilnius,2500.50,https://acme.lt,2026-10-01,Applied,"first, with comma"
            Globex,QA Engineer,,,,2026-10-02,,
            """;

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await response.ReadAsAsync<ApplicationImportResponse>()).ImportedCount);
        var list = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>("/api/applications", TestClientExtensions.Json);
        Assert.Equal(2, list!.TotalCount);
        var acme = list.Items.Single(application => application.CompanyName == "Acme");
        Assert.Equal(2500.50m, acme.Salary);
        Assert.Equal(ApplicationStatus.Applied, acme.Status);
        Assert.Equal("first, with comma", acme.Notes);
        var globex = list.Items.Single(application => application.CompanyName == "Globex");
        Assert.Equal(ApplicationStatus.Saved, globex.Status);
        Assert.Null(globex.Location);
    }

    [Fact]
    public async Task Import_WithWrongContentType_Returns415()
    {
        var (client, _) = await factory.CreateUserClientAsync();

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import",
            new StringContent(Header, Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Import_RequiresAuthenticationAndCsrf()
    {
        var anonymous = factory.CreateClient();
        var (authenticated, _) = await factory.CreateUserClientAsync();

        var unauthorized = await anonymous.PostAsync("/api/applications/import", Csv(Header));
        var missingCsrf = await authenticated.PostAsync("/api/applications/import", Csv(Header));

        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        Assert.Equal("Invalid CSRF token.", await missingCsrf.ReadTitleAsync());
    }

    [Fact]
    public async Task Import_LargerThanOneMegabyte_Returns413()
    {
        var response = await ImportAsync(Header + "\n" + new string('x', 1_048_577));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("Company,Title\nAcme,Dev", "header")]
    [InlineData(Header, "file")]
    [InlineData(Header + "\nAcme,Dev,Vilnius,lots,,2026-10-01,,", "row 2")]
    [InlineData(Header + "\nAcme,Dev,Vilnius,,,01/10/2026,,", "row 2")]
    [InlineData(Header + "\nAcme,Dev,Vilnius,,,2026-10-01,Hired,", "row 2")]
    [InlineData(Header + "\nAcme,Dev,Vilnius,,not-a-url,2026-10-01,,", "row 2")]
    [InlineData(Header + "\nAcme,Dev,Vilnius,,,2026-10-01,,\nonly,three,columns", "row 3")]
    [InlineData(Header + "\nAcme,\"Dev,Vilnius,,,2026-10-01,,", "line 2")]
    public async Task Import_WithInvalidCsv_Returns400WithErrorLocation(string csv, string expectedKey)
    {
        var response = await ImportAsync(csv);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expectedKey, (await response.ReadErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Import_WithTooManyRows_Returns400()
    {
        var rows = Enumerable.Range(1, 501).Select(row => $"Company {row},Dev,,,,2026-10-01,,");
        var csv = Header + "\n" + string.Join("\n", rows);

        var response = await ImportAsync(csv);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["file"], (await response.ReadErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Import_WithOneBadRow_SavesNothing()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var csv = Header + "\nAcme,Dev,,,,2026-10-01,,\n,Missing company,,,,2026-10-01,,";

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var list = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>("/api/applications", TestClientExtensions.Json);
        Assert.Equal(0, list!.TotalCount);
    }

    [Fact]
    public async Task Import_WhenSameUserHasActiveImport_Returns409_WhileOtherUsersCanImport()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var (otherClient, _) = await factory.CreateUserClientAsync();
        var user = await client.GetFromJsonAsync<UserResponse>("/api/auth/me", TestClientExtensions.Json);
        var guard = factory.Services.GetRequiredService<IImportConcurrencyGuard>();
        var csv = Header + "\nAcme,Dev,,,,2026-10-01,,";

        await using (var lease = await guard.TryAcquireAsync(user!.Id, CancellationToken.None))
        {
            Assert.NotNull(lease);
            var conflict = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal("A CSV import is already in progress.", await conflict.ReadTitleAsync());

            var list = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>("/api/applications", TestClientExtensions.Json);
            Assert.Equal(0, list!.TotalCount);
            var otherResponse = await otherClient.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));
            Assert.Equal(HttpStatusCode.OK, otherResponse.StatusCode);
        }

        var retry = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var afterRetry = await client.GetFromJsonAsync<PagedResponse<ApplicationResponse>>("/api/applications", TestClientExtensions.Json);
        Assert.Equal(1, afterRetry!.TotalCount);
    }

    [Fact]
    public async Task Import_WhenSameServerAlreadyImportsForUser_Returns409_UntilFinished()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var user = await client.GetFromJsonAsync<UserResponse>("/api/auth/me", TestClientExtensions.Json);
        var activeImports = factory.Services.GetRequiredService<ActiveImports>();
        var csv = Header + "\nAcme,Dev,,,,2026-10-01,,";

        Assert.True(activeImports.TryStart(user!.Id));
        var conflict = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));
        activeImports.Finish(user.Id);
        var retry = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(csv));

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Import_AfterInvalidCsv_CanRetry()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var invalid = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import", Csv(Header));
        var retry = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications/import",
            Csv(Header + "\nAcme,Dev,,,,2026-10-01,,"));

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }
}
