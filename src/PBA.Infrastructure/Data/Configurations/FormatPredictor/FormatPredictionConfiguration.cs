using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only: one prediction per version and channel, its time from the database clock.
public class FormatPredictionConfiguration : IEntityTypeConfiguration<FormatPrediction>
{
    public void Configure(EntityTypeBuilder<FormatPrediction> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Source).HasConversion<int>();
        builder.Property(p => p.PredictedAt).HasDefaultValueSql("now()").ValueGeneratedOnAdd();
        builder.HasOne<FormatModelVersion>().WithMany().HasForeignKey(p => p.VersionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(p => p.CohortChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ModelFeatureSnapshot>().WithMany().HasForeignKey(p => p.SnapshotId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.VersionId, p.CohortChannelId }).IsUnique();
        builder.HasIndex(p => p.PredictedAt);
        builder.ToTable(t => t.HasCheckConstraint("CK_FormatPredictions_ProbabilityInRange",
            "\"Probability\" >= 0 AND \"Probability\" <= 1"));
    }
}
