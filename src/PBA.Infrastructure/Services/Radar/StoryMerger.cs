using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.Radar;

/// <summary>
/// Recognises copies of one story by in-memory cosine similarity over embeddings and points them at a single
/// primary idea. No LLM/sidecar use. An idea that is not embedded and scored yet is left for a later batch, which
/// can still join it to the story or make it the primary.
/// </summary>
public sealed class StoryMerger(
    ApplicationDbContext db,
    IOptions<ClusteringOptions> options,
    IOptionsMonitor<RankingOptions> rankingOptions,
    ILogger<StoryMerger> logger)
{
    // The regular sweep, the brief and the alerts all merge. Two overlapping runs could leave a copy pointing at
    // another copy. One API process does all the merging, so a lock in this process is enough.
    private static readonly SemaphoreSlim OneMergeAtATime = new(1, 1);

    private readonly ClusteringOptions _options = options.Value;

    /// <summary>Works through every waiting idea, so a caller about to pick stories never sees an unmerged copy.</summary>
    public Task MergePendingAsync(CancellationToken ct) => RunAloneAsync(async () =>
    {
        while (await MergeNextAsync(ct) > 0) { }
    }, ct);

    /// <summary>Handles one batch of ideas not compared before.</summary>
    public Task MergeBatchAsync(CancellationToken ct) => RunAloneAsync(() => MergeNextAsync(ct), ct);

    private static async Task RunAloneAsync(Func<Task> merge, CancellationToken ct)
    {
        await OneMergeAtATime.WaitAsync(ct);
        try
        {
            await merge();
        }
        finally
        {
            OneMergeAtATime.Release();
        }
    }

    private async Task<int> MergeNextAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var since = now.AddHours(-_options.LookbackHours);

        var candidates = await db.Ideas
            .Where(i => i.Embedding != null
                && i.Score != null
                && i.DetectedAt >= since
                && i.DuplicateOfId == null
                && i.ClusteredAt == null)
            .OrderByDescending(i => i.Score)
            .Take(_options.MaxItemsPerSweep)
            .ToListAsync(ct);
        if (candidates.Count == 0) return 0;

        foreach (var group in await GroupCopiesAsync(candidates, since, ct))
            await MergeAsync(group, ct);

        foreach (var idea in candidates) idea.ClusteredAt = now;

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Merged copies: processed {Count} in-window ideas", candidates.Count);
        return candidates.Count;
    }

    /// <summary>Groups the new ideas with each other and with stories from earlier batches, because copies of one
    /// story often arrive hours or days apart. Matching an earlier copy counts as matching its story, which may
    /// itself be too old to compare. Returns only groups of two or more.</summary>
    private async Task<IReadOnlyList<IReadOnlyList<Idea>>> GroupCopiesAsync(
        IReadOnlyList<Idea> candidates, DateTimeOffset since, CancellationToken ct)
    {
        var earlier = await db.Ideas
            .AsNoTracking()
            .Where(i => i.Embedding != null
                && i.DetectedAt >= since
                && i.ClusteredAt != null)
            .Select(i => new { StoryId = i.DuplicateOfId ?? i.Id, i.Embedding })
            .ToListAsync(ct);

        var ids = candidates.Select(c => c.Id).Concat(earlier.Select(e => e.StoryId)).ToList();
        var vectors = candidates.Select(c => c.Embedding!).Concat(earlier.Select(e => e.Embedding!)).ToList();

        var groups = GroupSimilar(vectors, candidates.Count, rankingOptions.CurrentValue.DedupThreshold)
            .Select(g => g.Select(i => ids[i]).Distinct().ToList())
            .ToList();

        var groupedIds = groups.SelectMany(g => g).ToList();
        var ideas = await db.Ideas.Where(i => groupedIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        return groups.Select(g => g.Select(id => ideas[id]).ToList()).ToList();
    }

    // In-memory union-find (R-L3-dedup); no pgvector query, because EF InMemory can't run one. The first
    // newCount vectors are new; two earlier ones are never compared, since a past batch already did that.
    private static IEnumerable<IReadOnlyList<int>> GroupSimilar(
        IReadOnlyList<float[]> vectors, int newCount, double threshold)
    {
        var parent = Enumerable.Range(0, vectors.Count).ToArray();
        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }

        for (var i = 0; i < newCount; i++)
        {
            for (var j = i + 1; j < vectors.Count; j++)
            {
                if (VectorMath.CosineSimilarity(vectors[i], vectors[j]) >= threshold)
                    parent[Find(i)] = Find(j);
            }
        }

        return Enumerable.Range(0, vectors.Count)
            .GroupBy(Find)
            .Select(g => g.ToList())
            .Where(g => g.Count > 1)
            .ToList();
    }

    private async Task MergeAsync(IReadOnlyList<Idea> members, CancellationToken ct)
    {
        // Copies are hidden from the Idea Bank, so an idea the user saved, used or dismissed never becomes one.
        // Otherwise primary = highest brandFit. The derived Score is round(brandFit×10), a faithful proxy
        // within a group (true near-duplicates share a pre-filter side, so all members use the same Score
        // formula) and avoids re-snapshotting the profile here. Tie-break deterministically on the oldest
        // DetectedAt (the original story is the canonical primary), then Id, so the primary never depends on
        // EF load order.
        var primary = members
            .OrderByDescending(m => m.Status != IdeaStatus.New)
            .ThenByDescending(m => m.Score ?? 0)
            .ThenBy(m => m.DetectedAt)
            .ThenBy(m => m.Id)
            .First();

        var copies = members.Where(m => m.Id != primary.Id && m.Status == IdeaStatus.New).ToList();
        var copyIds = copies.Select(c => c.Id).ToList();
        var copiesOfCopies = await db.Ideas
            .Where(i => i.DuplicateOfId != null && copyIds.Contains(i.DuplicateOfId.Value))
            .ToListAsync(ct);
        foreach (var copy in copies.Concat(copiesOfCopies)) copy.DuplicateOfId = primary.Id;

        // What the reader already knows belongs to the story, whichever copy now represents it.
        var heardAt = members.Min(m => m.HeardAt);
        var alertedAt = members.Min(m => m.AlertedAt);
        foreach (var story in members.Except(copies))
        {
            story.HeardAt ??= heardAt;
            story.AlertedAt ??= alertedAt;
        }
    }
}
