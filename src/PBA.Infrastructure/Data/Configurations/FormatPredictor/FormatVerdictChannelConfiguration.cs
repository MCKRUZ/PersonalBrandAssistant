using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only: the channels a verdict scored, deleted with the channel or the verdict.
public class FormatVerdictChannelConfiguration : IEntityTypeConfiguration<FormatVerdictChannel>
{
    public void Configure(EntityTypeBuilder<FormatVerdictChannel> builder)
    {
        builder.HasKey(c => new { c.VerdictId, c.CohortChannelId });
        builder.Property(c => c.Source).HasConversion<int>();
        builder.HasOne<FormatModelVerdict>().WithMany().HasForeignKey(c => c.VerdictId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(c => c.CohortChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => c.ScoredAt);
    }
}
