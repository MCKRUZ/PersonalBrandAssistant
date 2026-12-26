using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived result, one per video per reading day; the composite key makes a second write for a day impossible.
public class CohortVideoOutcomeConfiguration : IEntityTypeConfiguration<CohortVideoOutcome>
{
    public void Configure(EntityTypeBuilder<CohortVideoOutcome> builder)
    {
        builder.HasKey(o => new { o.CohortVideoId, o.Day });
        builder.Property(o => o.Status).HasConversion<int>();
        builder.Property(o => o.Source).HasConversion<int>();
        builder.HasOne<CohortVideo>().WithMany().HasForeignKey(o => o.CohortVideoId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint("CK_CohortVideoOutcomes_MissingHasNoReading", MissingHasNoReadingSql()));
        builder.HasIndex(o => o.SettledAt);
        builder.HasIndex(o => o.Source);
    }

    // Age and every level flag are null exactly when the result is Missing.
    private static string MissingHasNoReadingSql()
    {
        const string reading = "\"AgeHours\" {0} AND \"ReachedLevel1\" {0} AND \"ReachedLevel2\" {0} AND \"ReachedLevel3\" {0}";
        var missing = (int)ReadingStatus.Missing;
        return $"(\"Status\" = {missing} AND {string.Format(reading, "IS NULL")}) "
               + $"OR (\"Status\" <> {missing} AND {string.Format(reading, "IS NOT NULL")})";
    }
}
