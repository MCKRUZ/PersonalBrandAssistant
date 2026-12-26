using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Writes the collector's pass record. Every write uses its own context, so a step that threw and left bad
/// tracked entities in the pass's shared context can't stop the record being saved. Each step's ending is saved
/// as it ends, so a crash keeps what already finished.
/// </summary>
public sealed class CollectorPassStore(IDbContextFactory<ApplicationDbContext> factory, TimeProvider timeProvider)
{
    public async Task<CollectorDayState> ReadDayAsync(DateOnly day, DataSource source, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var passes = await db.CollectorPassRuns.AsNoTracking()
            .Where(p => p.QuotaDay == day && p.Source == source)
            .Select(p => new { p.Id, p.Attempt, p.CompletedAt })
            .ToListAsync(ct);
        var attemptOf = passes.ToDictionary(p => p.Id, p => p.Attempt);
        var ids = attemptOf.Keys.ToList();
        var steps = await db.CollectorStepRuns.AsNoTracking()
            .Where(s => ids.Contains(s.CollectorPassRunId))
            .Select(s => new { s.CollectorPassRunId, s.Step, s.Ending })
            .ToListAsync(ct);
        var last = steps
            .GroupBy(s => s.Step, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.MaxBy(s => attemptOf[s.CollectorPassRunId])!.Ending, StringComparer.Ordinal);
        var latestCompleted = passes.Count > 0 && passes.MaxBy(p => p.Attempt)!.CompletedAt is not null;
        return new CollectorDayState(passes.Count, latestCompleted, last);
    }

    public async Task<Guid> OpenAsync(DateOnly day, DataSource source, int attempt,
        IReadOnlyDictionary<string, string> settings, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var pass = new CollectorPassRun
        {
            QuotaDay = day, Source = source, Attempt = attempt, StartedAt = timeProvider.GetUtcNow(), Settings = settings,
        };
        db.CollectorPassRuns.Add(pass);
        await db.SaveChangesAsync(ct);
        return pass.Id;
    }

    public async Task SaveStepAsync(Guid passId, string step, StepOutcome outcome, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.CollectorStepRuns.Add(new CollectorStepRun
        {
            CollectorPassRunId = passId, Step = step, Ending = outcome.Ending, Due = outcome.Due, Done = outcome.Done,
            Refusals = outcome.Refusals, EndedAt = timeProvider.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task CompleteAsync(Guid passId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var pass = await db.CollectorPassRuns.SingleAsync(p => p.Id == passId, ct);
        pass.CompletedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordRefusalAsync(DateOnly day, DataSource source, string reason, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.CollectorRetentionRefusals.SingleOrDefaultAsync(r => r.QuotaDay == day && r.Source == source, ct);
        if (row is null)
        {
            row = new CollectorRetentionRefusal { QuotaDay = day, Source = source, FirstAt = now, LastReason = reason };
            db.CollectorRetentionRefusals.Add(row);
        }

        row.Count++;
        row.LastAt = now;
        row.LastReason = reason.Length > 500 ? reason[..500] : reason;
        await db.SaveChangesAsync(ct);
    }
}
