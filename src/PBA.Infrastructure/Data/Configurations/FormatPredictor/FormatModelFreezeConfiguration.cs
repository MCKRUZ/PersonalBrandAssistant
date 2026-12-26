using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Derived, append-only: one freeze per source (Q38). Its versions and verdict are deleted with it.
public class FormatModelFreezeConfiguration : IEntityTypeConfiguration<FormatModelFreeze>
{
    public void Configure(EntityTypeBuilder<FormatModelFreeze> builder)
    {
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Source).HasConversion<int>();
        builder.Property(f => f.OutcomeSettingsJson).HasColumnType("jsonb").IsRequired();
        builder.Property(f => f.OutcomeSettingsHash).IsRequired().HasMaxLength(64);
        builder.Property(f => f.AcceptedLabellerVersions).HasJsonbConversion<IReadOnlyList<string>, List<string>>();
        builder.Property(f => f.FormatIds).HasJsonbConversion<IReadOnlyList<Guid>, List<Guid>>();
        builder.HasIndex(f => f.Source).IsUnique();
        builder.HasIndex(f => f.FrozenAt);
    }
}
