using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own. One row per (QuotaDay, Source), updated in place.
public class CollectorRetentionRefusalConfiguration : IEntityTypeConfiguration<CollectorRetentionRefusal>
{
    public void Configure(EntityTypeBuilder<CollectorRetentionRefusal> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Source).HasConversion<int>();
        builder.Property(r => r.LastReason).IsRequired().HasMaxLength(500);
        builder.HasIndex(r => new { r.QuotaDay, r.Source }).IsUnique();
        builder.HasIndex(r => r.LastAt);
    }
}
