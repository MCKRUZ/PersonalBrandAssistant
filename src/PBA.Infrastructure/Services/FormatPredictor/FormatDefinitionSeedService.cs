using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Inserts formats whose Key is missing, all as Proposed and active. It never updates, reactivates or deletes
/// an existing row, so the owner's edits in the database always stand; the file only seeds new formats.
/// </summary>
public sealed class FormatDefinitionSeedService(IAppDbContext db, IFormatDefinitionSource source, TimeProvider timeProvider)
    : IFormatDefinitionSeedService
{
    public async Task<int> SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = (await db.FormatDefinitions.Select(f => f.Key).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var now = timeProvider.GetUtcNow();
        var missing = source.Load().Where(seed => !existing.Contains(seed.Key)).ToList();
        foreach (var seed in missing)
        {
            db.FormatDefinitions.Add(new FormatDefinition
            {
                Key = seed.Key,
                Name = seed.Name,
                Description = seed.Description,
                ExpectedLength = seed.ExpectedLength,
                SearchQueries = [.. seed.SearchQueries],
                AiFeasibility = seed.AiFeasibility,
                WorkPerVideo = seed.WorkPerVideo,
                RatingStatus = RatingStatus.Proposed,
                IsActive = true,
                CreatedAt = now,
            });
        }

        if (missing.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return missing.Count;
    }
}
