using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.Radar;

/// <summary>
/// Marks near-duplicate ideas using in-memory cosine similarity over embeddings (replaces the old
/// LLM clusterer). Gated on full embedding coverage of the window (R-H1) so it never picks a wrong
/// primary mid-backfill; within a group the highest-brandFit idea is primary, unless the reader already
/// knows another one. No LLM/sidecar use.
/// </summary>
public sealed class IdeaDedupService(
    IServiceScopeFactory scopeFactory,
    IOptions<ClusteringOptions> options,
    IOptionsMonitor<RankingOptions> rankingOptions,
    ILogger<IdeaDedupService> logger) : BackgroundService
{
    private readonly ClusteringOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DedupBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Idea dedup sweep failed");
            }

            await Task.Delay(TimeSpan.FromMinutes(_options.IntervalMinutes), stoppingToken);
        }
    }

    internal async Task DedupBatchAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var dedupThreshold = rankingOptions.CurrentValue.DedupThreshold; // snapshot once per sweep

        var since = DateTimeOffset.UtcNow.AddHours(-_options.LookbackHours);

        // Gate (R-H1): if any in-window idea is still unembedded, dedup could pick a wrong primary; bail.
        if (await db.Ideas.AnyAsync(i => i.DetectedAt >= since && i.Embedding == null, ct))
        {
            logger.LogInformation("Dedup gated: in-window ideas still unembedded");
            return;
        }

        var candidates = await db.Ideas
            .Where(i => i.Embedding != null
                && i.DetectedAt >= since
                && i.DuplicateOfId == null
                && i.ClusteredAt == null)
            .OrderByDescending(i => i.Score)
            .Take(_options.MaxItemsPerSweep)
            .ToListAsync(ct);
        if (candidates.Count == 0) return;

        foreach (var group in await GroupCopiesAsync(db, candidates, since, dedupThreshold, ct))
            await MergeAsync(db, group, ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var idea in candidates) idea.ClusteredAt = now;

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Dedup sweep: processed {Count} in-window ideas", candidates.Count);
    }

    /// <summary>Groups the new ideas with each other and with stories from earlier sweeps, because copies of one
    /// story often arrive hours or days apart. Returns only groups of two or more.</summary>
    private static async Task<IReadOnlyList<IReadOnlyList<Idea>>> GroupCopiesAsync(
        ApplicationDbContext db, IReadOnlyList<Idea> candidates, DateTimeOffset since, double threshold, CancellationToken ct)
    {
        var earlier = await db.Ideas
            .AsNoTracking()
            .Where(i => i.Embedding != null
                && i.DetectedAt >= since
                && i.DuplicateOfId == null
                && i.ClusteredAt != null)
            .Select(i => new { i.Id, i.Embedding })
            .ToListAsync(ct);

        var ids = candidates.Select(c => c.Id).Concat(earlier.Select(e => e.Id)).ToList();
        var vectors = candidates.Select(c => c.Embedding!).Concat(earlier.Select(e => e.Embedding!)).ToList();

        // In-memory cosine grouping via union-find (R-L3-dedup); no pgvector query (EF InMemory can't run
        // one). Two earlier stories are never compared: a past sweep already did that.
        var parent = Enumerable.Range(0, ids.Count).ToArray();
        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }

        for (var i = 0; i < candidates.Count; i++)
        {
            for (var j = i + 1; j < ids.Count; j++)
            {
                if (VectorMath.CosineSimilarity(vectors[i], vectors[j]) >= threshold)
                    parent[Find(i)] = Find(j);
            }
        }

        var groups = Enumerable.Range(0, ids.Count)
            .GroupBy(Find, i => ids[i])
            .Where(g => g.Count() > 1)
            .Select(g => g.ToList())
            .ToList();

        var groupedIds = groups.SelectMany(g => g).ToList();
        var ideas = await db.Ideas.Where(i => groupedIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        return groups.Select(g => g.Select(id => ideas[id]).ToList()).ToList();
    }

    /// <summary>Points every copy at one primary. An idea the reader has already met (briefed, alerted, heard,
    /// saved, dismissed) is never turned into a copy: hiding it would bring the story back as new.</summary>
    private static async Task MergeAsync(ApplicationDbContext db, IReadOnlyList<Idea> members, CancellationToken ct)
    {
        var memberIds = members.Select(m => m.Id).ToList();
        var briefedIds = await db.DigestItems
            .Where(d => memberIds.Contains(d.IdeaId))
            .Select(d => d.IdeaId)
            .ToHashSetAsync(ct);
        bool IsKnownToReader(Idea m) =>
            m.HeardAt != null || m.AlertedAt != null || m.Status != IdeaStatus.New || briefedIds.Contains(m.Id);

        // Otherwise primary = highest brandFit. The derived Score is round(brandFit×10), a faithful proxy
        // within a group (true near-duplicates share a pre-filter side, so all members use the same Score
        // formula) and avoids re-snapshotting the profile here. Tie-break deterministically on the oldest
        // DetectedAt (the original story is the canonical primary), then Id, so the primary never depends on
        // EF load order.
        var primary = members
            .OrderByDescending(m => m.HeardAt != null)
            .ThenByDescending(IsKnownToReader)
            .ThenByDescending(m => m.Score ?? 0)
            .ThenBy(m => m.DetectedAt)
            .ThenBy(m => m.Id)
            .First();

        var copies = members.Where(m => m.Id != primary.Id && !IsKnownToReader(m)).ToList();
        var copyIds = copies.Select(c => c.Id).ToList();
        var copiesOfCopies = await db.Ideas
            .Where(i => i.DuplicateOfId != null && copyIds.Contains(i.DuplicateOfId.Value))
            .ToListAsync(ct);

        foreach (var copy in copies.Concat(copiesOfCopies)) copy.DuplicateOfId = primary.Id;
    }
}
