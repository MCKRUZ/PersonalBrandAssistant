using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only (slice 8 plan, section 5): one score per prediction, never changed.
public class OwnerPredictionScoreConfiguration : IEntityTypeConfiguration<OwnerPredictionScore>
{
    public void Configure(EntityTypeBuilder<OwnerPredictionScore> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Source).HasConversion<int>();
        builder.Property(s => s.Ending).HasConversion<int>();
        builder.Property(s => s.ScoredAt).HasDefaultValueSql("now()").ValueGeneratedOnAdd();
        builder.Property(s => s.ViewCountEpochsJson).HasColumnType("jsonb");
        builder.HasOne<OwnerPrediction>().WithMany().HasForeignKey(s => s.OwnerPredictionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => s.OwnerPredictionId).IsUnique();
        builder.HasIndex(s => s.ScoredAt);
    }
}
