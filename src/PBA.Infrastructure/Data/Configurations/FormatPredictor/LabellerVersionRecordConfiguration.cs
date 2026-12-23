using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own, kept indefinitely. Holds no YouTube data.
public class LabellerVersionRecordConfiguration : IEntityTypeConfiguration<LabellerVersionRecord>
{
    public void Configure(EntityTypeBuilder<LabellerVersionRecord> builder)
    {
        builder.HasKey(r => new { r.Source, r.LabellerVersion });
        builder.Property(r => r.Source).HasConversion<int>();
        builder.Property(r => r.LabellerVersion).HasMaxLength(32);
        builder.Property(r => r.PromptHash).IsRequired().HasMaxLength(64);
        builder.Property(r => r.FormatIds).HasJsonbConversion<IReadOnlyList<Guid>, List<Guid>>();
        builder.Property(r => r.CheckGate).HasConversion<int?>();
    }
}
