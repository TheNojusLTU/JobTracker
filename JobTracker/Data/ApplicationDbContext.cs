using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using JobTracker.Models;

namespace JobTracker.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    internal const string DocumentApplicationConstraint = "FK_Documents_JobApplications_ApplicationId";
    internal const string InterviewApplicationConstraint = "FK_Interviews_JobApplications_ApplicationId";
    internal const string TimelineApplicationConstraint = "FK_ApplicationTimelineEntries_JobApplications_ApplicationId";

    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();

    public DbSet<Interview> Interviews => Set<Interview>();

    public DbSet<ApplicationTimelineEntry> ApplicationTimelineEntries => Set<ApplicationTimelineEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        var documents = builder.Entity<ApplicationDocument>();
        documents.Property(document => document.FileName).HasMaxLength(200);
        documents.HasOne(document => document.Application)
            .WithMany()
            .HasForeignKey(document => document.ApplicationId)
            .HasConstraintName(DocumentApplicationConstraint)
            .OnDelete(DeleteBehavior.SetNull);

        var interviews = builder.Entity<Interview>();
        interviews.HasOne(interview => interview.Application)
            .WithMany()
            .HasForeignKey(interview => interview.ApplicationId)
            .HasConstraintName(InterviewApplicationConstraint)
            .OnDelete(DeleteBehavior.Cascade);
        interviews.HasIndex(interview => new { interview.ApplicationId, interview.StartsAt });

        builder.Entity<JobApplication>().Property(application => application.Status).IsConcurrencyToken();
        var timeline = builder.Entity<ApplicationTimelineEntry>();
        timeline.Property(entry => entry.Note).HasMaxLength(ApplicationTimelineEntry.NoteLengthLimit);
        timeline.HasOne(entry => entry.Application)
            .WithMany(application => application.TimelineEntries)
            .HasForeignKey(entry => entry.ApplicationId)
            .HasConstraintName(TimelineApplicationConstraint)
            .OnDelete(DeleteBehavior.Cascade);
        timeline.HasIndex(entry => new { entry.ApplicationId, entry.RecordedAt, entry.Id });
    }
}
