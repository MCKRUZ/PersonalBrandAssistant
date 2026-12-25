using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only (slice 7 plan 4.2): one record per channel and model, deleted with its channel.
public class ModelFeatureSnapshotConfiguration : IEntityTypeConfiguration<ModelFeatureSnapshot>
{
    public void Configure(EntityTypeBuilder<ModelFeatureSnapshot> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Model).HasConversion<int>();
        builder.Property(s => s.Source).HasConversion<int>();
        builder.Property(s => s.FeaturesJson).HasColumnType("jsonb").IsRequired();
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(s => s.CohortChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.CohortChannelId, s.Model }).IsUnique();
        builder.HasIndex(s => s.WrittenAt);
        builder.HasIndex(s => s.Source);
        builder.ToTable(t => t.HasCheckConstraint("CK_ModelFeatureSnapshots_ModelIsAOrB",
            $"\"Model\" IN ({(int)FormatModelKind.A}, {(int)FormatModelKind.B})"));
    }
}
