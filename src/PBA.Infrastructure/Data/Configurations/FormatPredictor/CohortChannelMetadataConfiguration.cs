using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Metadata, one-to-one with its channel: the channel ID is both key and foreign key. Cascade-deleted with it.
public class CohortChannelMetadataConfiguration : IEntityTypeConfiguration<CohortChannelMetadata>
{
    public void Configure(EntityTypeBuilder<CohortChannelMetadata> builder)
    {
        builder.ToTable("CohortChannelMetadata");
        builder.HasKey(m => m.CohortChannelId);
        builder.Property(m => m.UploadsPlaylistId).IsRequired().HasMaxLength(64);
        builder.Property(m => m.Source).HasConversion<int>();
        builder.HasOne<CohortChannel>().WithOne().HasForeignKey<CohortChannelMetadata>(m => m.CohortChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => m.RefreshedAt);
        builder.HasIndex(m => m.Source);
    }
}
