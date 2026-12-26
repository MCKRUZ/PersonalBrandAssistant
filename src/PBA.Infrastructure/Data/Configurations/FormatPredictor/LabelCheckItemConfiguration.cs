using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived. Cascade-deleted with its sample; a deleted video leaves the item with no video, so it can't be answered.
public class LabelCheckItemConfiguration : IEntityTypeConfiguration<LabelCheckItem>
{
    public void Configure(EntityTypeBuilder<LabelCheckItem> builder)
    {
        builder.HasKey(i => new { i.SampleId, i.Position });
        builder.Property(i => i.LlmStoryType).HasConversion<int?>();
        builder.Property(i => i.OwnerStoryType).HasConversion<int?>();
        builder.Property(i => i.DropReason).HasConversion<int?>();
        builder.Property(i => i.Source).HasConversion<int>();
        builder.HasOne<LabelCheckSample>().WithMany().HasForeignKey(i => i.SampleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CohortVideo>().WithMany().HasForeignKey(i => i.CohortVideoId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<FormatDefinition>().WithMany().HasForeignKey(i => i.LlmFormatDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FormatDefinition>().WithMany().HasForeignKey(i => i.OwnerFormatDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => i.CreatedAt);
        builder.HasIndex(i => i.CohortVideoId);
    }
}
