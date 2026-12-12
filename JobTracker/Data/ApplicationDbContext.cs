using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using JobTracker.Models;

namespace JobTracker.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    internal const string DocumentApplicationConstraint = "FK_Documents_JobApplications_ApplicationId";
    internal const string InterviewApplicationConstraint = "FK_Interviews_JobApplications_ApplicationId";

    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();

    public DbSet<Interview> Interviews => Set<Interview>();

    public DbSet<StatusChange> StatusChanges => Set<StatusChange>();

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

        builder.Entity<StatusChange>()
            .HasOne(change => change.Application)
            .WithMany(application => application.StatusChanges)
            .HasForeignKey(change => change.ApplicationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
