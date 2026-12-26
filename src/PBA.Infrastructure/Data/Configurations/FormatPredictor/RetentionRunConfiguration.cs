using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own. Evidence of each retention sweep for the YouTube audit.
public class RetentionRunConfiguration : IEntityTypeConfiguration<RetentionRun>
{
    public void Configure(EntityTypeBuilder<RetentionRun> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.DeletedByTable)
            .HasJsonbConversion<IReadOnlyDictionary<string, int>, Dictionary<string, int>>();
        builder.Property(r => r.FailedTables).HasJsonbConversion<IReadOnlyList<string>, List<string>>();
        builder.HasIndex(r => r.StartedAt);
    }
}
