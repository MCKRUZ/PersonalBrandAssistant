using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived. Cascade-deleted with its video; a format can't be deleted while a label names it.
public class VideoLabelConfiguration : IEntityTypeConfiguration<VideoLabel>
{
    public void Configure(EntityTypeBuilder<VideoLabel> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.LabellerVersion).IsRequired().HasMaxLength(32);
        builder.Property(l => l.RequestedModel).IsRequired().HasMaxLength(128);
        builder.Property(l => l.PromptHash).IsRequired().HasMaxLength(64);
        builder.Property(l => l.LastError).HasMaxLength(32);
        builder.Property(l => l.StoryType).HasConversion<int?>();
        builder.Property(l => l.Source).HasConversion<int>();
        builder.HasOne<CohortVideo>().WithMany().HasForeignKey(l => l.CohortVideoId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<FormatDefinition>().WithMany().HasForeignKey(l => l.FormatDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.CohortVideoId, l.LabellerVersion }).IsUnique();
        builder.HasIndex(l => l.FirstAttemptAt);
        builder.HasIndex(l => l.Source);
    }
}
