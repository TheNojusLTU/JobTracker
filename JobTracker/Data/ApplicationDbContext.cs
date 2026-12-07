using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using JobTracker.Models;

namespace JobTracker.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    internal const string InterviewApplicationConstraint = "FK_Interviews_JobApplications_ApplicationId";

    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    public DbSet<Interview> Interviews => Set<Interview>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        var interviews = builder.Entity<Interview>();
        interviews.HasOne(interview => interview.Application)
            .WithMany()
            .HasForeignKey(interview => interview.ApplicationId)
            .HasConstraintName(InterviewApplicationConstraint)
            .OnDelete(DeleteBehavior.Cascade);
        interviews.HasIndex(interview => new { interview.ApplicationId, interview.StartsAt });
    }
}
