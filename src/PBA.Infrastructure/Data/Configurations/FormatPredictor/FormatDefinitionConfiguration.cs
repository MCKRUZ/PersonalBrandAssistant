using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Own data. Restricted on delete from both dependents: deleting a format must never delete a cohort.
public class FormatDefinitionConfiguration : IEntityTypeConfiguration<FormatDefinition>
{
    public void Configure(EntityTypeBuilder<FormatDefinition> builder)
    {
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Key).IsRequired().HasMaxLength(100);
        builder.HasIndex(f => f.Key).IsUnique();
        builder.Property(f => f.Name).IsRequired().HasMaxLength(200);
        builder.Property(f => f.Description).IsRequired();
        builder.Property(f => f.ExpectedLength).HasConversion<int>();
        builder.Property(f => f.RatingStatus).HasConversion<int>();
        builder.Property(f => f.SearchQueries).HasJsonbConversion<IReadOnlyList<string>, List<string>>();
        builder.HasIndex(f => f.CreatedAt);
    }
}
