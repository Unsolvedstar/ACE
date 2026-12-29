using AcmeHR.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AcmeHR.Infrastructure.Persistence.Configurations;

public class AgentActionAuditConfiguration : IEntityTypeConfiguration<AgentActionAudit>
{
    public void Configure(EntityTypeBuilder<AgentActionAudit> builder)
    {
        builder.ToTable("AgentActionAudits");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.ArgumentsJson).IsRequired();
        builder.Property(a => a.Summary).IsRequired().HasMaxLength(AgentActionAudit.MaxSummaryLength);
        builder.Property(a => a.ResultDetail).HasMaxLength(AgentActionAudit.MaxResultDetailLength);

        builder.Property(a => a.ToolName).HasConversion<string>().HasMaxLength(30);
        // A decision only counts if nobody else has made one in the meantime.
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();

        builder.HasOne(a => a.Board)
            .WithMany()
            .HasForeignKey(a => a.BoardId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(a => a.Conversation)
            .WithMany()
            .HasForeignKey(a => a.ConversationId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(a => a.RequestedByEmployee)
            .WithMany()
            .HasForeignKey(a => a.RequestedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.DecidedByEmployee)
            .WithMany()
            .HasForeignKey(a => a.DecidedByEmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.TargetTask)
            .WithMany()
            .HasForeignKey(a => a.TargetTaskId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(a => new { a.BoardId, a.Status });
    }
}
