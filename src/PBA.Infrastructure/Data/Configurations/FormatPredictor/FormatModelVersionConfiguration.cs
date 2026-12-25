using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only: one fitted model per freeze, kind and level. Lives only in the database.
public class FormatModelVersionConfiguration : IEntityTypeConfiguration<FormatModelVersion>
{
    public void Configure(EntityTypeBuilder<FormatModelVersion> builder)
    {
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Kind).HasConversion<int>();
        builder.Property(v => v.Source).HasConversion<int>();
        builder.Property(v => v.FeatureSetVersion).IsRequired().HasMaxLength(32);
        builder.Property(v => v.ModelJson).HasColumnType("jsonb").IsRequired();
        builder.HasOne<FormatModelFreeze>().WithMany().HasForeignKey(v => v.FreezeId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(v => new { v.FreezeId, v.Kind, v.Level }).IsUnique();
        builder.HasIndex(v => v.CreatedAt);
    }
}
