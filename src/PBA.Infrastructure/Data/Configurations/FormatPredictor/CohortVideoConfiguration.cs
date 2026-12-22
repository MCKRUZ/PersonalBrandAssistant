using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived key row for a tracked video. Cascade-deleted with its channel; its children cascade from it.
public class CohortVideoConfiguration : IEntityTypeConfiguration<CohortVideo>
{
    public void Configure(EntityTypeBuilder<CohortVideo> builder)
    {
        builder.HasKey(v => v.Id);
        builder.Property(v => v.VideoId).IsRequired().HasMaxLength(64);
        builder.HasIndex(v => v.VideoId).IsUnique();
        builder.Property(v => v.Status).HasConversion<int>();
        builder.Property(v => v.Source).HasConversion<int>();
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(v => v.CohortChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_CohortVideos_FixtureIdPrefix", FixtureIdConstraint.Sql(nameof(CohortVideo.VideoId))));
        builder.HasIndex(v => v.Status);
        builder.HasIndex(v => v.SettleBy);
        builder.HasIndex(v => v.EarlySettleBy);
        builder.HasIndex(v => v.AbsentSince);
        builder.HasIndex(v => v.LastConfirmedAt);
        builder.HasIndex(v => v.FirstSeenAt);
        builder.HasIndex(v => v.Source);
    }
}
