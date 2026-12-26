using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Metadata from videos.list, one-to-one with its video. Cascade-deleted with it.
public class CohortVideoFlagsConfiguration : IEntityTypeConfiguration<CohortVideoFlags>
{
    public void Configure(EntityTypeBuilder<CohortVideoFlags> builder)
    {
        builder.ToTable("CohortVideoFlags");
        builder.HasKey(f => f.CohortVideoId);
        builder.Property(f => f.CategoryId).IsRequired().HasMaxLength(32);
        builder.Property(f => f.Source).HasConversion<int>();
        builder.HasOne<CohortVideo>().WithOne().HasForeignKey<CohortVideoFlags>(f => f.CohortVideoId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(f => f.RefreshedAt);
        builder.HasIndex(f => f.Source);
    }
}
