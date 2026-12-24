using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own. The (QuotaDay, Bucket, Source) index serves the guard's spend query.
public class QuotaLedgerEntryConfiguration : IEntityTypeConfiguration<QuotaLedgerEntry>
{
    public void Configure(EntityTypeBuilder<QuotaLedgerEntry> builder)
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Bucket).HasConversion<int>();
        builder.Property(e => e.Source).HasConversion<int>();
        builder.Property(e => e.Outcome).HasConversion<int>();
        builder.Property(e => e.Method).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Step).HasMaxLength(50);
        builder.HasIndex(e => new { e.QuotaDay, e.Bucket, e.Source });
        builder.HasIndex(e => e.At);
        builder.HasIndex(e => e.Source);
    }
}
