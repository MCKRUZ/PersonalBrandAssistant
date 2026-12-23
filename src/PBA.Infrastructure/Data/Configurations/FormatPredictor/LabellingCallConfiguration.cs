using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own spend record. No foreign key, so a video's deletion never erases what its labelling cost.
public class LabellingCallConfiguration : IEntityTypeConfiguration<LabellingCall>
{
    public void Configure(EntityTypeBuilder<LabellingCall> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.LabellerVersion).IsRequired().HasMaxLength(32);
        builder.Property(c => c.Source).HasConversion<int>();
        builder.HasIndex(c => new { c.QuotaDay, c.Source });
        builder.HasIndex(c => c.At);
    }
}
