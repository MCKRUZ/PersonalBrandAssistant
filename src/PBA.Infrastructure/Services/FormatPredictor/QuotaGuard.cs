using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Meters the Format Predictor's own calls against its own ceilings. It never claims to know the YouTube
/// project's total spend: publishing and the analytics poller spend from the same project.
/// <para>Accounting rules:</para>
/// <list type="bullet">
/// <item>Every ledger row counts toward the ceiling whatever its outcome. Reserved counts, because a crash
/// between the call and the update leaves one behind; Failed counts, because Google charges invalid requests.</item>
/// <item>A refused reservation writes nothing. A reservation is allowed when used + cost &lt;= ceiling.</item>
/// <item>A bucket is closed for the rest of its quota day when a persisted QuotaExceeded row exists for
/// (day, bucket, source), so closure survives a restart.</item>
/// <item>Spend is filtered by source, so fixture spend never counts against the live budget.</item>
/// </list>
/// <para>Concurrency: the semaphore serialises reservations within this process only. A second machine
/// running with the flags on and the same API key is a second collector on the same Google project, and
/// this ledger cannot see it.</para>
/// Each call uses its own short-lived context from the factory, never the caller's, so neither side's
/// failure can flush or lose the other's work.
/// </summary>
public sealed class QuotaGuard(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider) : IQuotaGuard
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Result<Guid>> ReserveAsync(
        QuotaBucket bucket, string method, int units, DataSource source, CancellationToken ct, string? step = null)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var now = timeProvider.GetUtcNow();
            var day = QuotaDay.For(now);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var rows = db.QuotaLedgerEntries.Where(e => e.QuotaDay == day && e.Bucket == bucket && e.Source == source);

            if (await rows.AnyAsync(e => e.Outcome == QuotaCallOutcome.QuotaExceeded, ct))
            {
                return PublicChannelErrorCodes.Failure<Guid>(
                    PublicChannelErrorCodes.QuotaExceeded, $"bucket {bucket} closed for quota day {day}");
            }

            var used = await rows.SumAsync(e => e.Units, ct);
            var ceiling = CeilingFor(bucket, options.CurrentValue.Quota);
            if (used + units > ceiling)
            {
                return PublicChannelErrorCodes.Failure<Guid>(PublicChannelErrorCodes.QuotaRefused,
                    $"bucket {bucket}: used {used} + {units} would pass the ceiling of {ceiling} for {day}");
            }

            var entry = new QuotaLedgerEntry
            {
                Id = Guid.NewGuid(), QuotaDay = day, Bucket = bucket, Method = method, Units = units,
                Source = source, Outcome = QuotaCallOutcome.Reserved, At = now, Step = step,
            };
            db.QuotaLedgerEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return Result<Guid>.Success(entry.Id);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CompleteAsync(Guid ledgerEntryId, QuotaCallOutcome outcome, CancellationToken ct,
        int? requested = null, int? returned = null)
    {
        if (outcome == QuotaCallOutcome.Reserved)
        {
            throw new ArgumentException("A call must complete as Succeeded, Failed, QuotaExceeded or RateLimited.", nameof(outcome));
        }

        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var entry = await db.QuotaLedgerEntries.FindAsync([ledgerEntryId], ct);
        if (entry is null)
        {
            return; // Only possible once retention has removed the row, 400 days on.
        }

        entry.Outcome = outcome;
        entry.Requested = requested;
        entry.Returned = returned;
        await db.SaveChangesAsync(ct);
    }

    private static int CeilingFor(QuotaBucket bucket, FormatPredictorQuotaOptions quota) => bucket switch
    {
        QuotaBucket.Shared => quota.SharedDailyUnits,
        QuotaBucket.Search => quota.SearchDailyCalls,
        QuotaBucket.BatchGetStats => quota.BatchGetStatsDailyCalls,
        _ => throw new ArgumentOutOfRangeException(nameof(bucket), bucket, "Unknown quota bucket."),
    };
}
