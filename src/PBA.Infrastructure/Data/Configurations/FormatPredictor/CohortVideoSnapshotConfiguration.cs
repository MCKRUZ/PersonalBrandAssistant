using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Statistics, one per video per quota day. The unique index also serves as the foreign-key index.
public class CohortVideoSnapshotConfiguration : IEntityTypeConfiguration<CohortVideoSnapshot>
{
    public void Configure(EntityTypeBuilder<CohortVideoSnapshot> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Source).HasConversion<int>();
        builder.HasOne<CohortVideo>().WithMany().HasForeignKey(s => s.CohortVideoId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.CohortVideoId, s.CapturedOn }).IsUnique();
        builder.HasIndex(s => s.CapturedAt);
        builder.HasIndex(s => s.Source);
    }
}
