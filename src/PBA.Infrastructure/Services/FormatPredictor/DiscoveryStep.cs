using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Runs today's discovery plan: date-ordered searches over a fixed recency window, every hit recorded, and
/// each channel never seen before stored as a Candidate in the stratum of the format that found it first.
/// Each search is saved on its own, so one failed save or one bad search never loses the rest of the pass.
/// </summary>
public sealed class DiscoveryStep(
    ApplicationDbContext db,
    IPublicChannelDataSource source,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<DiscoveryStep> logger) : ICollectorStep
{
    // A query that returned its last page, or failed, is not paged any deeper this pass.
    private const string Exhausted = "\0exhausted";

    public string Name => CollectorStepNames.Discovery;

    async Task<StepOutcome> ICollectorStep.RunAsync(CancellationToken ct) => (await RunAsync(ct)).ToOutcome();

    public async Task<DiscoveryRunResult> RunAsync(CancellationToken ct)
    {
        var settings = options.CurrentValue;
        var now = timeProvider.GetUtcNow();
        var day = QuotaDay.For(now);
        var publishedAfter = now - TimeSpan.FromDays(settings.Discovery.PublishedWithinDays);

        var budget = await ReadSearchBudgetAsync(day, settings.Quota.SearchDailyCalls, ct);
        var formats = await LoadPlannerFormatsAsync(ct);
        var plan = DiscoveryPlanner.Plan(formats, settings.Enrolment.StratumTarget, budget, day.DayNumber);
        var belowTarget = formats.Count(f => f.EnrolledCount < settings.Enrolment.StratumTarget);
        var searches = 0;

        var tokens = new Dictionary<(Guid FormatId, string Query), string>();
        foreach (var planned in plan)
        {
            string? token = null;
            if (planned.PageIndex > 0
                && (!tokens.TryGetValue((planned.FormatDefinitionId, planned.Query), out token) || token == Exhausted))
            {
                continue;
            }

            var stop = await ExecuteSearchAsync(planned, token, publishedAfter, tokens, ct);
            if (stop is not null)
            {
                return new DiscoveryRunResult(belowTarget, searches, stop);
            }

            searches++;
        }

        return new DiscoveryRunResult(belowTarget, searches, null);
    }

    // A planning estimate only: the quota guard inside the metered source still enforces the real ceiling.
    private async Task<int> ReadSearchBudgetAsync(DateOnly day, int dailyCalls, CancellationToken ct)
    {
        var rows = await db.QuotaLedgerEntries.AsNoTracking()
            .Where(e => e.QuotaDay == day && e.Bucket == QuotaBucket.Search && e.Source == source.Source)
            .Select(e => new { e.Units, e.Outcome })
            .ToListAsync(ct);
        return rows.Any(r => r.Outcome == QuotaCallOutcome.QuotaExceeded)
            ? 0
            : Math.Max(0, dailyCalls - rows.Sum(r => r.Units));
    }

    private async Task<IReadOnlyList<PlannerFormat>> LoadPlannerFormatsAsync(CancellationToken ct)
    {
        var src = source.Source;
        var formats = await db.FormatDefinitions.AsNoTracking().Where(f => f.IsActive).ToListAsync(ct);
        // Was enrolled: a later vanish must not free the slot (selection by outcome).
        var enrolled = await db.CohortChannels.AsNoTracking()
            .Where(c => c.EnrolledAt != null && c.Source == src)
            .GroupBy(c => c.StratumFormatId)
            .Select(g => new { FormatId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.FormatId, g => g.Count, ct);
        var lastRuns = await db.DiscoveryRuns.AsNoTracking()
            .Where(r => r.Source == src)
            .GroupBy(r => r.FormatDefinitionId)
            .Select(g => new { FormatId = g.Key, LastRunAt = g.Max(r => r.RanAt) })
            .ToDictionaryAsync(g => g.FormatId, g => g.LastRunAt, ct);
        return formats.Select(f => new PlannerFormat(f.Id, f.Key, f.SearchQueries, enrolled.GetValueOrDefault(f.Id),
            lastRuns.TryGetValue(f.Id, out var last) ? last : null)).ToList();
    }

    /// <summary>One search and its save. Returns the stop code when the step must stop, else null.</summary>
    private async Task<string?> ExecuteSearchAsync(PlannedSearch planned, string? token, DateTimeOffset publishedAfter,
        Dictionary<(Guid FormatId, string Query), string> tokens, CancellationToken ct)
    {
        var key = (planned.FormatDefinitionId, planned.Query);
        var ranAt = timeProvider.GetUtcNow();
        var result = await source.SearchVideosAsync(new SearchRequest(planned.Query, publishedAfter, token), ct);
        if (!result.IsSuccess)
        {
            var code = PublicChannelErrorCodes.CodeOf(result);
            if (PublicChannelErrorCodes.EndsStep(code))
            {
                logger.LogWarning("Discovery stopped for this pass: search returned {Code}", code);
                return code;
            }

            logger.LogWarning("Discovery search for {Query} failed with {Code}; skipping it", planned.Query, code);
            tokens[key] = Exhausted;
            return null;
        }

        // An unsaved page is lost: following its token would skip it for good, so the query rests until the next pass.
        var page = result.Value!;
        var saved = await SaveSearchAsync(planned, publishedAfter, ranAt, page.Hits, ct);
        tokens[key] = saved ? page.NextPageToken ?? Exhausted : Exhausted;
        return null;
    }

    private async Task<bool> SaveSearchAsync(PlannedSearch planned, DateTimeOffset publishedAfter, DateTimeOffset ranAt,
        IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var src = source.Source;
        try
        {
            var run = new DiscoveryRun
            {
                FormatDefinitionId = planned.FormatDefinitionId, Query = planned.Query, PublishedAfter = publishedAfter,
                RanAt = ranAt, ResultCount = hits.Count, Source = src,
            };
            db.DiscoveryRuns.Add(run);
            db.DiscoveryHits.AddRange(hits.Select((h, i) => new DiscoveryHit
            {
                DiscoveryRunId = run.Id, Rank = i + 1, VideoId = h.VideoId, ChannelId = h.ChannelId, FoundAt = ranAt, Source = src,
            }));
            await AddNewCandidatesAsync(planned.FormatDefinitionId, ranAt, hits, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Discovery could not save the search for {Query}; continuing", planned.Query);
            return false;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // The existence check has no Source filter, because the unique index on ChannelId spans all sources.
    // It is explicit because InMemory would not enforce that index. Existing channels are never updated.
    private async Task AddNewCandidatesAsync(Guid formatId, DateTimeOffset ranAt, IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var ids = hits.Select(h => h.ChannelId).Distinct(StringComparer.Ordinal).ToList();
        var known = await db.CohortChannels.AsNoTracking().Where(c => ids.Contains(c.ChannelId))
            .Select(c => c.ChannelId).ToListAsync(ct);
        db.CohortChannels.AddRange(ids.Except(known, StringComparer.Ordinal).Select(id => new CohortChannel
        {
            ChannelId = id, Status = CohortStatus.Candidate, StratumFormatId = formatId, FirstFoundAt = ranAt,
            Source = source.Source, EvaluationCount = 0,
        }));
    }
}
