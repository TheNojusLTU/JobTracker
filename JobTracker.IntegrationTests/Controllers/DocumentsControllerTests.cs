using System.Net;
using System.Net.Http.Json;
using JobTracker.Api;

namespace JobTracker.IntegrationTests.Controllers;

[Collection(PostgresFactory.CollectionName)]
public class DocumentsControllerTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    private static readonly byte[] CvContent = "%PDF-1.7\nSample CV\n%%EOF"u8.ToArray();

    [Fact]
    public async Task Owner_CanUploadAttachDownloadDetachAndDeleteDocument()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var application = await CreateApplicationAsync(client);
        var document = await UploadAsync(client);
        Assert.Null(document.ApplicationId);
        Assert.Equal(CvContent.Length, document.SizeBytes);

        var attach = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/documents/{document.Id}/attachment",
            new { applicationId = application.Id });
        Assert.Equal(HttpStatusCode.OK, attach.StatusCode);
        var attached = await attach.ReadAsAsync<DocumentResponse>();
        Assert.Equal(application.Id, attached.ApplicationId);
        Assert.Equal(application.CompanyName, attached.CompanyName);
        Assert.Equal(application.JobTitle, attached.JobTitle);

        var list = await client.GetFromJsonAsync<DocumentResponse[]>("/api/documents", TestClientExtensions.Json);
        Assert.Equal(attached, Assert.Single(list!));

        var download = await client.GetAsync($"/api/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("cv.pdf", download.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType?.MediaType);
        Assert.True(download.Headers.CacheControl?.NoStore);
        Assert.Equal(CvContent, await download.Content.ReadAsByteArrayAsync());

        var detach = await client.SendWithCsrfAsync(HttpMethod.Put, $"/api/documents/{document.Id}/attachment",
            new { applicationId = (int?)null });
        Assert.Equal(HttpStatusCode.OK, detach.StatusCode);
        Assert.Null((await detach.ReadAsAsync<DocumentResponse>()).ApplicationId);

        var delete = await client.SendWithCsrfAsync(HttpMethod.Delete, $"/api/documents/{document.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/documents/{document.Id}/download")).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<DocumentResponse[]>("/api/documents", TestClientExtensions.Json))!);
    }

    [Fact]
    public async Task DocumentOperations_RespectOwnershipAndRequireCsrfForWrites()
    {
        var (owner, _) = await factory.CreateUserClientAsync();
        var (other, _) = await factory.CreateUserClientAsync();
        var otherApplication = await CreateApplicationAsync(other);
        var document = await UploadAsync(owner);
        var attachmentUrl = $"/api/documents/{document.Id}/attachment";

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/documents")).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<DocumentResponse[]>("/api/documents", TestClientExtensions.Json))!);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/documents/{document.Id}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendWithCsrfAsync(HttpMethod.Delete, $"/api/documents/{document.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendWithCsrfAsync(HttpMethod.Put, attachmentUrl,
            new { applicationId = otherApplication.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.SendWithCsrfAsync(HttpMethod.Put, attachmentUrl,
            new { applicationId = otherApplication.Id })).StatusCode);

        using var foreignUpload = Form("cv.pdf", CvContent, otherApplication.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.SendWithCsrfAsync(HttpMethod.Post, "/api/documents", foreignUpload)).StatusCode);

        using var uploadWithoutCsrf = Form("cv.pdf", CvContent);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync("/api/documents", uploadWithoutCsrf)).StatusCode);
    }

    [Theory]
    [InlineData("cv.html", 5, HttpStatusCode.BadRequest)]
    [InlineData("cv.pdf", 0, HttpStatusCode.BadRequest)]
    [InlineData("cv.pdf", 5 * 1024 * 1024 + 1, HttpStatusCode.RequestEntityTooLarge)]
    public async Task Upload_RejectsUnsupportedEmptyAndOversizedFiles(string fileName, int size, HttpStatusCode expected)
    {
        var (client, _) = await factory.CreateUserClientAsync();
        using var form = Form(fileName, new byte[size]);

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/documents", form);

        Assert.Equal(expected, response.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<DocumentResponse[]>("/api/documents", TestClientExtensions.Json))!);
    }

    [PostgresFact]
    public async Task DeleteApplication_DetachesDocumentWithoutDeletingStoredFile()
    {
        var connectionString = Environment.GetEnvironmentVariable("JOBTRACKER_TEST_POSTGRES");
        Assert.False(string.IsNullOrWhiteSpace(connectionString), "JOBTRACKER_TEST_POSTGRES is required for PostgreSQL tests.");
        await using var postgres = new PostgresFactory(connectionString);
        var (client, _) = await postgres.CreateUserClientAsync();
        var application = await CreateApplicationAsync(client);
        var document = await UploadAsync(client, application.Id);
        Assert.Equal(application.Id, document.ApplicationId);

        var delete = await client.SendWithCsrfAsync(HttpMethod.Delete, $"/api/applications/{application.Id}");

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var list = await client.GetFromJsonAsync<DocumentResponse[]>("/api/documents", TestClientExtensions.Json);
        var retained = Assert.Single(list!);
        Assert.Equal(document.Id, retained.Id);
        Assert.Null(retained.ApplicationId);
        Assert.Equal(CvContent, await client.GetByteArrayAsync($"/api/documents/{document.Id}/download"));
    }

    private static async Task<ApplicationResponse> CreateApplicationAsync(HttpClient client)
    {
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/applications",
            new { companyName = "Acme", jobTitle = "Developer", applicationDate = "2026-12-01" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsAsync<ApplicationResponse>();
    }

    private static async Task<DocumentResponse> UploadAsync(HttpClient client, int? applicationId = null)
    {
        using var form = Form("cv.pdf", CvContent, applicationId);
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/documents", form);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsAsync<DocumentResponse>();
    }

    private static MultipartFormDataContent Form(string fileName, byte[] bytes, int? applicationId = null)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", fileName);
        if (applicationId is { } id)
        {
            form.Add(new StringContent(id.ToString(System.Globalization.CultureInfo.InvariantCulture)), "applicationId");
        }

        return form;
    }
}
