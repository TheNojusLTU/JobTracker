using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using JobTracker.Api;
using JobTracker.Filters;
using JobTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobTracker.Controllers;

[ApiController]
[Authorize]
[Route("api/interviews")]
[Tags("Interviews")]
[ServiceFilter(typeof(ValidateCsrfTokenFilter))]
public sealed class InterviewsController(IInterviewService interviews) : ControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Authenticated user has no id claim.");

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<InterviewResponse>>> List(
        CancellationToken cancellationToken,
        [FromQuery] int? applicationId = null,
        [FromQuery] bool upcoming = true,
        [FromQuery, Range(1, PagingExtensions.MaxPageSize)] int? limit = null) =>
        Ok(await interviews.ListAsync(UserId, applicationId, upcoming, cancellationToken, limit));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<InterviewResponse>> Get(int id, CancellationToken cancellationToken)
    {
        var interview = await interviews.GetAsync(id, UserId, cancellationToken);
        return interview is null ? NotFound() : Ok(interview);
    }

    [HttpPost("/api/applications/{applicationId:int}/interviews")]
    public async Task<ActionResult<InterviewResponse>> Create(
        int applicationId, InterviewRequest request, CancellationToken cancellationToken)
    {
        var interview = await interviews.CreateAsync(applicationId, UserId, request, cancellationToken);
        return interview is null ? NotFound() : CreatedAtAction(nameof(Get), new { id = interview.Id }, interview);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<InterviewResponse>> Update(
        int id, InterviewRequest request, CancellationToken cancellationToken)
    {
        var interview = await interviews.UpdateAsync(id, UserId, request, cancellationToken);
        return interview is null ? NotFound() : Ok(interview);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken) =>
        await interviews.DeleteAsync(id, UserId, cancellationToken) ? NoContent() : NotFound();
}
