using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived. At most one open sample per source and labeller version, enforced by the database.
public class LabelCheckSampleConfiguration : IEntityTypeConfiguration<LabelCheckSample>
{
    public void Configure(EntityTypeBuilder<LabelCheckSample> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.LabellerVersion).IsRequired().HasMaxLength(32);
        builder.Property(s => s.Source).HasConversion<int>();
        builder.Property(s => s.Gate).HasConversion<int?>();
        builder.HasIndex(s => new { s.Source, s.LabellerVersion }).IsUnique()
            .HasFilter("\"ClosedAt\" IS NULL").HasDatabaseName("IX_LabelCheckSamples_OneOpenPerVersion");
        builder.HasIndex(s => s.CreatedAt);
    }
}
