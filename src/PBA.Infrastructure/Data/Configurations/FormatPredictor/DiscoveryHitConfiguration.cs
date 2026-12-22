using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived. Cascade-deleted with its run at the database level, because the sweeper deletes with ExecuteDeleteAsync.
public class DiscoveryHitConfiguration : IEntityTypeConfiguration<DiscoveryHit>
{
    public void Configure(EntityTypeBuilder<DiscoveryHit> builder)
    {
        builder.HasKey(h => h.Id);
        builder.Property(h => h.VideoId).IsRequired().HasMaxLength(64);
        builder.Property(h => h.ChannelId).IsRequired().HasMaxLength(64);
        builder.Property(h => h.Source).HasConversion<int>();
        builder.HasOne<DiscoveryRun>().WithMany().HasForeignKey(h => h.DiscoveryRunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_DiscoveryHits_FixtureIdPrefix", FixtureIdConstraint.Sql(nameof(DiscoveryHit.ChannelId))));
        builder.HasIndex(h => h.FoundAt);
        builder.HasIndex(h => h.Source);
    }
}
