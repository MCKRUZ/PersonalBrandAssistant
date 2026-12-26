using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only. Cascade-deleted with its channel.
public class EnrolmentDecisionConfiguration : IEntityTypeConfiguration<EnrolmentDecision>
{
    public void Configure(EntityTypeBuilder<EnrolmentDecision> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Outcome).HasConversion<int>();
        builder.Property(d => d.Source).HasConversion<int>();
        builder.Property(d => d.RulesVersion).IsRequired().HasMaxLength(32);
        builder.Property(d => d.Reasons)
            .HasJsonbConversion<IReadOnlyList<PBA.Domain.Enums.EnrolmentReasonResult>, List<PBA.Domain.Enums.EnrolmentReasonResult>>();
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(d => d.CohortChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(d => d.DecidedAt);
        builder.HasIndex(d => d.Source);
    }
}
