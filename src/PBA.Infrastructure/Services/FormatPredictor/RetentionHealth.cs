using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// "Can't delete, don't collect": unhealthy when no retention run has completed, the last one is more than
/// 26 hours old, or it failed on any table. Skipped approval-dependent deletes are a warning, not a failure.
/// </summary>
public sealed class RetentionHealth(ApplicationDbContext db, TimeProvider timeProvider) : IRetentionHealth
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(26);

    public async Task<RetentionHealthVerdict> CheckAsync(CancellationToken ct)
    {
        var lastCompleted = await db.RetentionRuns.AsNoTracking()
            .Where(r => r.CompletedAt != null)
            .OrderByDescending(r => r.CompletedAt)
            .FirstOrDefaultAsync(ct);
        return Evaluate(lastCompleted, timeProvider.GetUtcNow());
    }

    internal static RetentionHealthVerdict Evaluate(RetentionRun? lastCompleted, DateTimeOffset now)
    {
        if (lastCompleted?.CompletedAt is not { } completedAt)
        {
            return new RetentionHealthVerdict(false, "no completed retention run", null);
        }

        var age = now - completedAt;
        if (age > MaxAge)
        {
            return new RetentionHealthVerdict(false,
                $"last completed retention run is {age.TotalHours:F1} hours old (limit {MaxAge.TotalHours:F0})", lastCompleted);
        }

        return lastCompleted.FailedTables.Count > 0
            ? new RetentionHealthVerdict(false,
                $"last retention run failed on: {string.Join(", ", lastCompleted.FailedTables)}", lastCompleted)
            : new RetentionHealthVerdict(true, null, lastCompleted);
    }
}
