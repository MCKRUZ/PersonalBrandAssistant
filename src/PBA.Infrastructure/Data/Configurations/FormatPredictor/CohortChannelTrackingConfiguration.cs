using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived coverage record, one-to-one with its channel. Cascade-deleted with it.
public class CohortChannelTrackingConfiguration : IEntityTypeConfiguration<CohortChannelTracking>
{
    public void Configure(EntityTypeBuilder<CohortChannelTracking> builder)
    {
        builder.ToTable("CohortChannelTracking");
        builder.HasKey(t => t.CohortChannelId);
        builder.Property(t => t.Source).HasConversion<int>();
        builder.HasOne<CohortChannel>().WithOne().HasForeignKey<CohortChannelTracking>(t => t.CohortChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => t.StartedAt);
        builder.HasIndex(t => t.Source);
    }
}
