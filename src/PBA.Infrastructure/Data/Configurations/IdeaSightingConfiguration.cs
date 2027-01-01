using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities;

namespace PBA.Infrastructure.Data.Configurations;

public class IdeaSightingConfiguration : IEntityTypeConfiguration<IdeaSighting>
{
    public void Configure(EntityTypeBuilder<IdeaSighting> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.ReporterKey).IsRequired().HasMaxLength(250);
        builder.Property(s => s.ReporterName).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Url).HasColumnType("text");

        builder.HasOne(s => s.Idea)
            .WithMany(i => i.Sightings)
            .HasForeignKey(s => s.IdeaId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.IdeaSource)
            .WithMany()
            .HasForeignKey(s => s.IdeaSourceId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(s => new { s.IdeaId, s.ReporterKey }).IsUnique();
        builder.HasIndex(s => s.SeenAt);
    }
}
