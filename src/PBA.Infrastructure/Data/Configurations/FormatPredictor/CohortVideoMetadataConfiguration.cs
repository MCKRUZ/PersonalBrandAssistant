using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Metadata, one-to-one with its video: the video ID is both key and foreign key. Cascade-deleted with it.
public class CohortVideoMetadataConfiguration : IEntityTypeConfiguration<CohortVideoMetadata>
{
    public void Configure(EntityTypeBuilder<CohortVideoMetadata> builder)
    {
        builder.ToTable("CohortVideoMetadata");
        builder.HasKey(m => m.CohortVideoId);
        builder.Property(m => m.Source).HasConversion<int>();
        builder.HasOne<CohortVideo>().WithOne().HasForeignKey<CohortVideoMetadata>(m => m.CohortVideoId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => m.RefreshedAt);
        builder.HasIndex(m => m.Source);
    }
}
