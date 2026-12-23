using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Inserts formats whose Key is missing, all as Proposed and active. It never updates, reactivates or deletes
/// an existing row, so the owner's edits in the database always stand; the file only seeds new formats. A key
/// equal to the labeller's "none" answer is refused, and nothing is seeded.
/// </summary>
public sealed class FormatDefinitionSeedService(IAppDbContext db, IFormatDefinitionSource source, TimeProvider timeProvider)
    : IFormatDefinitionSeedService
{
    public async Task<int> SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = (await db.FormatDefinitions.Select(f => f.Key).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var now = timeProvider.GetUtcNow();
        var seeds = source.Load();
        if (seeds.Any(s => string.Equals(s.Key, VideoLabelPrompt.NoneKey, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"A format key may not be '{VideoLabelPrompt.NoneKey}': it is the labeller's answer for no format.");
        }

        var missing = seeds.Where(seed => !existing.Contains(seed.Key)).ToList();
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
