using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own. One attempt per (QuotaDay, Source, Attempt); its step endings cascade with it.
public class CollectorPassRunConfiguration : IEntityTypeConfiguration<CollectorPassRun>
{
    public void Configure(EntityTypeBuilder<CollectorPassRun> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Source).HasConversion<int>();
        builder.Property(r => r.Settings)
            .HasJsonbConversion<IReadOnlyDictionary<string, string>, Dictionary<string, string>>();
        builder.HasIndex(r => new { r.QuotaDay, r.Source, r.Attempt }).IsUnique();
        builder.HasIndex(r => r.StartedAt);
        builder.HasMany<CollectorStepRun>().WithOne().HasForeignKey(s => s.CollectorPassRunId).OnDelete(DeleteBehavior.Cascade);
    }
}
