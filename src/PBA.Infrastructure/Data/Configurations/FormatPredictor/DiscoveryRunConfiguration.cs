using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived. Restricted from its format; cascades to its hits (configured on DiscoveryHit).
public class DiscoveryRunConfiguration : IEntityTypeConfiguration<DiscoveryRun>
{
    public void Configure(EntityTypeBuilder<DiscoveryRun> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Query).IsRequired().HasMaxLength(500);
        builder.Property(r => r.Source).HasConversion<int>();
        builder.HasOne<FormatDefinition>().WithMany().HasForeignKey(r => r.FormatDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.RanAt);
        builder.HasIndex(r => r.Source);
    }
}
