using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Text from videos.list, one-to-one with its video. Cascade-deleted with it. Titles are unbounded.
public class CohortVideoTextConfiguration : IEntityTypeConfiguration<CohortVideoText>
{
    public void Configure(EntityTypeBuilder<CohortVideoText> builder)
    {
        builder.ToTable("CohortVideoText");
        builder.HasKey(t => t.CohortVideoId);
        builder.Property(t => t.Title).IsRequired();
        builder.Property(t => t.Source).HasConversion<int>();
        builder.HasOne<CohortVideo>().WithOne().HasForeignKey<CohortVideoText>(t => t.CohortVideoId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => t.RefreshedAt);
        builder.HasIndex(t => t.Source);
    }
}
