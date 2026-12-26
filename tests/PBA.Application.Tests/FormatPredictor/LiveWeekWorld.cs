using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using H = PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

/// <summary>Plants ledger rows and pass records for the live-week tests. Today is 2026-07-01; Pacific days start at
/// 07:00 UTC in July.</summary>
internal sealed class LiveWeekWorld : IDisposable
{
    public ApplicationDbContext Db { get; } = H.CreateContext();

    public static DateTimeOffset StartOf(DateOnly day) => new(day.ToDateTime(new TimeOnly(7, 0)), TimeSpan.Zero);

    public void Ledger(DateOnly day, QuotaBucket bucket, string method, QuotaCallOutcome outcome = QuotaCallOutcome.Succeeded,
        string? step = null, int units = 1, int? requested = null, int? returned = null, DataSource source = DataSource.Fixture)
    {
        Db.QuotaLedgerEntries.Add(new QuotaLedgerEntry
        {
            QuotaDay = day, Bucket = bucket, Method = method, Units = units, Outcome = outcome, Step = step,
            Requested = requested, Returned = returned, Source = source, At = StartOf(day).AddHours(1),
        });
        Db.SaveChanges();
    }

    /// <summary>One attempt and the steps it recorded, each as (step, ending, due, done).</summary>
    public CollectorPassRun Pass(DateOnly day, int attempt, IReadOnlyDictionary<string, string>? settings = null,
        DataSource source = DataSource.Fixture, params (string Step, string Ending, int Due, int Done)[] steps)
    {
        var pass = new CollectorPassRun
        {
            QuotaDay = day, Source = source, Attempt = attempt, StartedAt = StartOf(day).AddHours(attempt),
            CompletedAt = StartOf(day).AddHours(attempt).AddMinutes(30), Settings = settings ?? new Dictionary<string, string>(),
        };
        Db.CollectorPassRuns.Add(pass);
        foreach (var (step, ending, due, done) in steps)
        {
            Db.CollectorStepRuns.Add(new CollectorStepRun
            {
                CollectorPassRunId = pass.Id, Step = step, Ending = ending, Due = due, Done = done,
                EndedAt = pass.StartedAt.AddMinutes(10),
            });
        }

        Db.SaveChanges();
        return pass;
    }

    /// <summary>A day every point of Q26 that the report checks passes: all five steps finished, one search answered.</summary>
    public void GoodDay(DateOnly day)
    {
        Pass(day, 1, null, DataSource.Fixture,
            (CollectorStepNames.Discovery, CollectorStepEndings.Finished, 3, 3),
            (CollectorStepNames.Tracking, CollectorStepEndings.Finished, 40, 40),
            (CollectorStepNames.ExistenceSweep, CollectorStepEndings.Finished, 5, 5),
            (CollectorStepNames.Enrolment, PublicChannelErrorCodes.QuotaRefused, 9, 4),
            (CollectorStepNames.Labelling, "DailyCap", 10, 8));
        Ledger(day, QuotaBucket.Search, QuotaLedgerMethods.Search, step: CollectorStepNames.Discovery, returned: 12);
    }

    public void Refusal(DateOnly day, int count) =>
        Save(new CollectorRetentionRefusal
        {
            QuotaDay = day, Source = DataSource.Fixture, Count = count, FirstAt = StartOf(day), LastAt = StartOf(day).AddHours(count),
            LastReason = "FIXTURE retention reason",
        });

    public void Save(object entity)
    {
        Db.Add(entity);
        Db.SaveChanges();
    }

    public async Task<LiveWeekDto> ReadAsync(DataSource source = DataSource.Fixture) =>
        await LiveWeekStatusReader.ReadAsync(Db, H.Settings(), source, default);

    public void Dispose() => Db.Dispose();
}
