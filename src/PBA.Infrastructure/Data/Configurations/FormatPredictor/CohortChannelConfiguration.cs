using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived key row. Restricted from its stratum format; its children cascade from it (configured on each child).
public class CohortChannelConfiguration : IEntityTypeConfiguration<CohortChannel>
{
    public void Configure(EntityTypeBuilder<CohortChannel> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.ChannelId).IsRequired().HasMaxLength(64);
        builder.HasIndex(c => c.ChannelId).IsUnique();
        builder.Property(c => c.Status).HasConversion<int>();
        builder.Property(c => c.Source).HasConversion<int>();
        builder.HasOne<FormatDefinition>().WithMany().HasForeignKey(c => c.StratumFormatId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_CohortChannels_FixtureIdPrefix", FixtureIdConstraint.Sql(nameof(CohortChannel.ChannelId))));
        builder.HasIndex(c => c.FirstFoundAt);
        builder.HasIndex(c => c.LastConfirmedAt);
        builder.HasIndex(c => c.Source);
    }
}
