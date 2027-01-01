using Microsoft.EntityFrameworkCore;
using PBA.Application.Common;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Application.Features.Ideas;

/// <summary>The one way a story enters PBA. A story PBA has not met becomes an idea; either way, the
/// reporter's first mention of it is kept as a sighting.</summary>
public static class StoryRecorder
{
    /// <summary>Adds to the context without saving, and returns the ideas that are new.</summary>
    public static async Task<IReadOnlyList<Idea>> RecordAsync(
        IAppDbContext db,
        StoryReporter reporter,
        IReadOnlyList<ReportedStory> stories,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var storiesByKey = stories
            .GroupBy(s => DeduplicationKeyGenerator.Generate(s.Url, s.Title))
            .ToDictionary(g => g.Key, g => g.First());
        var keys = storiesByKey.Keys.ToList();

        var knownIds = await FindKnownIdeasAsync(db, keys, ct);
        var alreadySighted = await FindSightedIdeasAsync(db, reporter, knownIds.Values.ToList(), ct);

        var added = new List<Idea>();
        foreach (var (key, story) in storiesByKey)
        {
            if (!knownIds.TryGetValue(key, out var ideaId))
            {
                var idea = ToIdea(story, reporter, key);
                db.Ideas.Add(idea);
                added.Add(idea);
                ideaId = idea.Id;
            }
            else if (alreadySighted.Contains(ideaId))
            {
                continue;
            }

            db.IdeaSightings.Add(new IdeaSighting
            {
                IdeaId = ideaId,
                IdeaSourceId = reporter.IdeaSourceId,
                ReporterKey = reporter.Key,
                ReporterName = reporter.Name,
                Url = story.Url,
                PublishedAt = story.PublishedAt.ToUniversalTime(),
                SeenAt = now
            });
        }

        return added;
    }

    // Older data holds several ideas with the same key, so this must pick one of them, and always the same one.
    private static async Task<Dictionary<string, Guid>> FindKnownIdeasAsync(
        IAppDbContext db, IReadOnlyList<string> keys, CancellationToken ct)
    {
        var saved = await db.Ideas
            .Where(i => keys.Contains(i.DeduplicationKey))
            .Select(i => new { i.Id, i.DeduplicationKey, i.DuplicateOfId, i.DetectedAt })
            .ToListAsync(ct);

        var known = saved
            .GroupBy(i => i.DeduplicationKey)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(i => i.DuplicateOfId != null).ThenBy(i => i.DetectedAt).ThenBy(i => i.Id).First().Id);

        // Ideas another feed added in this same cycle are not in the database yet.
        foreach (var idea in db.Ideas.Local.Where(i => keys.Contains(i.DeduplicationKey)))
            known.TryAdd(idea.DeduplicationKey, idea.Id);

        return known;
    }

    private static async Task<HashSet<Guid>> FindSightedIdeasAsync(
        IAppDbContext db, StoryReporter reporter, IReadOnlyList<Guid> ideaIds, CancellationToken ct) =>
        await db.IdeaSightings
            .Where(s => s.ReporterKey == reporter.Key && ideaIds.Contains(s.IdeaId))
            .Select(s => s.IdeaId)
            .ToHashSetAsync(ct);

    private static Idea ToIdea(ReportedStory story, StoryReporter reporter, string key) => new()
    {
        Title = story.Title,
        Description = story.Description,
        Url = story.Url,
        SourceName = reporter.Name,
        IdeaSourceId = reporter.IdeaSourceId,
        ThumbnailUrl = story.ThumbnailUrl,
        Category = story.Category,
        Tags = story.Tags.ToList(),
        Status = IdeaStatus.New,
        DetectedAt = story.PublishedAt.ToUniversalTime(),
        DeduplicationKey = key
    };
}
