using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// The owner's own words, append-only; they go only with their channel (slice 8 plan, section 5).
public class OwnerChannelNoteConfiguration : IEntityTypeConfiguration<OwnerChannelNote>
{
    public void Configure(EntityTypeBuilder<OwnerChannelNote> builder)
    {
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Source).HasConversion<int>();
        builder.Property(n => n.WrittenAt).HasDefaultValueSql("now()").ValueGeneratedOnAdd();
        builder.Property(n => n.Text).HasMaxLength(OwnerChannelNote.MaxLength);
        builder.HasOne<CohortChannel>().WithMany().HasForeignKey(n => n.CohortChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(n => new { n.CohortChannelId, n.WrittenAt });
    }
}
