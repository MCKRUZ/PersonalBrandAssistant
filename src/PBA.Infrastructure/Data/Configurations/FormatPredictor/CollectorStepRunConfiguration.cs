using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own. A step ends once per attempt.
public class CollectorStepRunConfiguration : IEntityTypeConfiguration<CollectorStepRun>
{
    public void Configure(EntityTypeBuilder<CollectorStepRun> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Step).IsRequired().HasMaxLength(50);
        builder.Property(s => s.Ending).IsRequired().HasMaxLength(50);
        builder.HasIndex(s => new { s.CollectorPassRunId, s.Step }).IsUnique();
        builder.HasIndex(s => s.EndedAt);
    }
}
