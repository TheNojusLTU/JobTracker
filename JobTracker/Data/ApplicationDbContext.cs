using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using JobTracker.Models;

namespace JobTracker.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    internal const string DocumentApplicationConstraint = "FK_Documents_JobApplications_ApplicationId";

    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();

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
    }
}
