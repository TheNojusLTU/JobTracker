using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using JobTracker.Api;

namespace JobTracker.IntegrationTests.Controllers;

[Collection(PostgresFactory.CollectionName)]
public class DocumentsControllerTests(JobTrackerFactory factory) : IClassFixture<JobTrackerFactory>
{
    private static readonly byte[] CvContent = CreatePdf();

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

    [Theory]
    [InlineData("cv.pdf", "Not a PDF")]
    [InlineData("cv.pdf", "%PDF-1.7\nIncomplete PDF\n%%EOF")]
    [InlineData("cv.docx", "Not a DOCX")]
    public async Task Upload_RejectsContentThatDoesNotMatchTheFileExtension(string fileName, string contents)
    {
        var (client, _) = await factory.CreateUserClientAsync();
        using var form = Form(fileName, Encoding.UTF8.GetBytes(contents));

        await AssertInvalidUploadAsync(client, form);
    }

    [Fact]
    public async Task Upload_RejectsZipWithoutWordPackageMetadata()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        using var form = Form("cv.docx", CreateZip(("word/document.xml", "<document />")));

        await AssertInvalidUploadAsync(client, form);
    }

    [Fact]
    public async Task Upload_AcceptsPdfWithCrossReferenceStream()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        using var form = Form("cv.pdf", CreatePdf(useCrossReferenceStream: true));

        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/documents", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Upload_AcceptsWordPackageAndPreservesItOnDownload()
    {
        var (client, _) = await factory.CreateUserClientAsync();
        var docx = CreateZip(
            ("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """),
            ("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """),
            ("word/document.xml", """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body><w:p><w:r><w:t>Sample CV</w:t></w:r></w:p></w:body>
                </w:document>
                """));
        using var form = Form("cv.DOCX", docx);

        var upload = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/documents", form);

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var document = await upload.ReadAsAsync<DocumentResponse>();
        Assert.Equal(docx, await client.GetByteArrayAsync($"/api/documents/{document.Id}/download"));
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

    private static async Task AssertInvalidUploadAsync(HttpClient client, MultipartFormDataContent form)
    {
        var response = await client.SendWithCsrfAsync(HttpMethod.Post, "/api/documents", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("file", (await response.ReadErrorsAsync()).Keys);
        Assert.Empty((await client.GetFromJsonAsync<DocumentResponse[]>("/api/documents", TestClientExtensions.Json))!);
    }

    private static byte[] CreatePdf(bool useCrossReferenceStream = false)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << >> >>"
        };
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var index = 0; index < objects.Length; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }

        var xref = pdf.Length;
        if (useCrossReferenceStream)
        {
            offsets.Add(xref);
            var entries = new StringBuilder("0000000000FFFF");
            foreach (var offset in offsets)
            {
                entries.Append(CultureInfo.InvariantCulture, $"01{offset:X8}0000");
            }

            entries.Append('>');
            pdf.Append(CultureInfo.InvariantCulture,
                $"{offsets.Count} 0 obj\n<< /Type /XRef /Size {offsets.Count + 1} /Root 1 0 R /W [1 4 2] /Length {entries.Length} /Filter /ASCIIHexDecode >>\n");
            pdf.Append(CultureInfo.InvariantCulture, $"stream\n{entries}\nendstream\nendobj\nstartxref\n{xref}\n%%EOF\n");
            return Encoding.ASCII.GetBytes(pdf.ToString());
        }

        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static byte[] CreateZip(params (string Path, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }
}
