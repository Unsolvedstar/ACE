using AcmeHR.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AcmeHR.Infrastructure.Persistence.Configurations;

public class IncidentReviewStepConfiguration : IEntityTypeConfiguration<IncidentReviewStep>
{
    public void Configure(EntityTypeBuilder<IncidentReviewStep> builder)
    {
        builder.ToTable("IncidentReviewSteps");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Status)
            .HasConversion<string>()
            .HasMaxLength(30);

        builder.Property(s => s.Notes)
            .HasMaxLength(1000);

        builder.HasOne(s => s.IncidentReport)
            .WithMany(r => r.ReviewSteps)
            .HasForeignKey(s => s.IncidentReportId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
