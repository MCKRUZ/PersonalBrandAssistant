using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Statistics. One row per channel per quota day; cascade-deleted with its channel.
public class CohortChannelSnapshotConfiguration : IEntityTypeConfiguration<CohortChannelSnapshot>
{
    public void Configure(EntityTypeBuilder<CohortChannelSnapshot> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Source).HasConversion<int>();
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(s => s.CohortChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.CohortChannelId, s.CapturedOn }).IsUnique();
        builder.HasIndex(s => s.CapturedAt);
        builder.HasIndex(s => s.Source);
    }
}
