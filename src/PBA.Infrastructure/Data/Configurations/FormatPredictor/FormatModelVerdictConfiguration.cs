using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only: one verdict per freeze.
public class FormatModelVerdictConfiguration : IEntityTypeConfiguration<FormatModelVerdict>
{
    public void Configure(EntityTypeBuilder<FormatModelVerdict> builder)
    {
        builder.HasKey(v => v.Id);
        builder.Property(v => v.CloseReason).HasConversion<int>();
        builder.Property(v => v.ModelA).HasConversion<int>();
        builder.Property(v => v.ModelB).HasConversion<int>();
        builder.Property(v => v.Source).HasConversion<int>();
        builder.Property(v => v.FiguresJson).HasColumnType("jsonb").IsRequired();
        builder.Property(v => v.OutcomeSettingsHash).IsRequired().HasMaxLength(64);
        builder.HasOne<FormatModelFreeze>().WithMany().HasForeignKey(v => v.FreezeId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(v => v.FreezeId).IsUnique();
        builder.HasIndex(v => v.ScoredAt);
    }
}
