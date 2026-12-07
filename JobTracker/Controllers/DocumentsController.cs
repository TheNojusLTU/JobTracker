using System.Security.Claims;
using JobTracker.Api;
using JobTracker.Filters;
using JobTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobTracker.Controllers;

[ApiController]
[Authorize]
[Route("api/documents")]
[Tags("Documents")]
[ServiceFilter(typeof(ValidateCsrfTokenFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DocumentsController(IDocumentService documents) : ControllerBase
{
    private const int MaxFileBytes = 5 * 1024 * 1024;
    private const int MaxRequestBytes = MaxFileBytes + 64 * 1024;

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Authenticated user has no id claim.");

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DocumentResponse>>> List(CancellationToken cancellationToken) =>
        Ok(await documents.ListAsync(UserId, cancellationToken));

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<ActionResult<DocumentResponse>> Upload(
        IFormFile? file, [FromForm] int? applicationId, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return InvalidFile("Choose a non-empty PDF or DOCX file.");
        }

        if (file.Length > MaxFileBytes)
        {
            return Problem(statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Documents must be 5 MB or smaller.");
        }

        var fileName = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        if (fileName.Length is 0 or > 200 || fileName.Any(char.IsControl))
        {
            return InvalidFile("Use a file name of 200 characters or fewer without control characters.");
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is not (".pdf" or ".docx"))
        {
            return InvalidFile("Upload a PDF or DOCX file.");
        }

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, cancellationToken);
        var content = buffer.ToArray();
        if (!DocumentFormat.Matches(extension, content))
        {
            return InvalidFile("The file contents do not match a valid PDF or DOCX document.");
        }

        var uploaded = await documents.UploadAsync(UserId, applicationId, fileName, content, cancellationToken);
        return uploaded is null ? NotFound() : CreatedAtAction(nameof(Download), new { id = uploaded.Id }, uploaded);
    }

    [HttpPut("{id:int}/attachment")]
    public async Task<ActionResult<DocumentResponse>> SetAttachment(
        int id, DocumentAttachmentRequest request, CancellationToken cancellationToken)
    {
        var document = await documents.SetAttachmentAsync(id, UserId, request.ApplicationId, cancellationToken);
        return document is null ? NotFound() : Ok(document);
    }

    [HttpGet("{id:int}/download")]
    public async Task<IActionResult> Download(int id, CancellationToken cancellationToken)
    {
        var download = await documents.GetDownloadAsync(id, UserId, cancellationToken);
        if (download is null)
        {
            return NotFound();
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(download.Content, "application/octet-stream", download.FileName);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken) =>
        await documents.DeleteAsync(id, UserId, cancellationToken) ? NoContent() : NotFound();

    private ActionResult InvalidFile(string message)
    {
        ModelState.AddModelError("file", message);
        return ValidationProblem(ModelState);
    }
}
