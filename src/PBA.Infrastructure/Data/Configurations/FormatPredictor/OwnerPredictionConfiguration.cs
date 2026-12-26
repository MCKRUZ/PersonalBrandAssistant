using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only (slice 8 plan, section 5): one prediction per channel, model and level, its time from the
// database clock. ModelVersionId is deliberately not a foreign key: the record must outlive the freeze.
public class OwnerPredictionConfiguration : IEntityTypeConfiguration<OwnerPrediction>
{
    public void Configure(EntityTypeBuilder<OwnerPrediction> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Source).HasConversion<int>();
        builder.Property(p => p.Kind).HasConversion<int>();
        builder.Property(p => p.PlannedLength).HasConversion<int>();
        builder.Property(p => p.PredictedAt).HasDefaultValueSql("now()").ValueGeneratedOnAdd();
        builder.Property(p => p.OutcomeSettingsJson).HasColumnType("jsonb");
        builder.Property(p => p.InputsJson).HasColumnType("jsonb");
        builder.Property(p => p.OutcomeSettingsHash).HasMaxLength(64);
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(p => p.CohortChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.CohortChannelId, p.Kind, p.Level }).IsUnique();
        builder.HasIndex(p => p.PredictedAt);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_OwnerPredictions_ProbabilityInRange",
                "\"Probability\" >= 0 AND \"Probability\" <= 1 AND \"Low\" >= 0 AND \"High\" <= 1 AND \"Low\" <= \"High\"");
            t.HasCheckConstraint("CK_OwnerPredictions_VersionOnlyForModelA",
                "(\"Kind\" = 2) = (\"ModelVersionId\" IS NOT NULL)");
            t.HasCheckConstraint("CK_OwnerPredictions_CountsOnlyForBaselines",
                "(\"Kind\" = 2) = (\"Successes\" IS NULL) AND (\"Kind\" = 2) = (\"Failures\" IS NULL)");
        });
    }
}
