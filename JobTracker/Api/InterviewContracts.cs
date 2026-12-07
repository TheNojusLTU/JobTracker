using System.ComponentModel.DataAnnotations;
using JobTracker.Models;

namespace JobTracker.Api;

public sealed record InterviewRequest(
    [Required] DateTimeOffset? StartsAt,
    [Required, EnumDataType(typeof(InterviewType))] InterviewType? Type,
    [StringLength(Interview.LocationLimit)] string? Location,
    [StringLength(Interview.LinkLimit)] string? MeetingLink,
    [StringLength(Interview.InterviewerLimit)] string? Interviewer,
    [StringLength(Interview.NotesLimit)] string? Notes) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(MeetingLink) &&
            (!Uri.TryCreate(MeetingLink.Trim(), UriKind.Absolute, out var link) ||
             (link.Scheme != Uri.UriSchemeHttps && link.Scheme != Uri.UriSchemeHttp)))
        {
            yield return new ValidationResult("Enter a valid HTTP or HTTPS meeting link.", [nameof(MeetingLink)]);
        }
    }

    public void ApplyTo(Interview interview)
    {
        interview.StartsAt = StartsAt!.Value.ToUniversalTime();
        interview.Type = Type!.Value;
        interview.Location = OptionalText(Location);
        interview.MeetingLink = OptionalText(MeetingLink);
        interview.Interviewer = OptionalText(Interviewer);
        interview.Notes = OptionalText(Notes);
    }

    private static string? OptionalText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record InterviewResponse(
    int Id,
    int ApplicationId,
    string CompanyName,
    string JobTitle,
    DateTimeOffset StartsAt,
    InterviewType Type,
    string? Location,
    string? MeetingLink,
    string? Interviewer,
    string? Notes);
