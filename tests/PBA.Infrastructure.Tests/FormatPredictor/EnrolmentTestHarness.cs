using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Shared set-up for the enrolment tests: one InMemory store, a clock, settable options, hand-built fixture
/// channels, and an evaluator built fresh for each pass (as the collector does, one per pass scope).
/// </summary>
internal sealed class EnrolmentTestHarness
{
    public static readonly DateTimeOffset Start = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero); // noon Pacific
    public static readonly Guid StratumA = new("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid StratumB = new("bbbbbbbb-0000-0000-0000-000000000002");

    public InMemoryContextFactory Factory { get; } = new();
    public TestClock Clock { get; } = new(Start);
    public TestOptionsMonitor<FormatPredictorOptions> Options { get; } = new(new FormatPredictorOptions());

    public void Configure(FormatPredictorEnrolmentOptions? enrolment = null, FormatPredictorQuotaOptions? quota = null) =>
        Options.CurrentValue = new FormatPredictorOptions
        {
            Enrolment = enrolment ?? new FormatPredictorEnrolmentOptions(),
            Quota = quota ?? new FormatPredictorQuotaOptions(),
        };

    /// <summary>A fixture channel whose first upload was firstUploadDaysAgo days before Start.</summary>
    public static SyntheticChannel Channel(string id, int uploads = 5, int firstUploadDaysAgo = 30, long? subscribers = 100,
        DateTimeOffset? vanishedAt = null) => new(
        $"FIXTURE_UC{id}", $"FIXTURE_UU{id}", Start.AddDays(-firstUploadDaysAgo - 10), subscribers, ["q"], vanishedAt,
        [.. Enumerable.Range(0, uploads).Select(i =>
            new SyntheticVideo($"FIXTURE_v{id}_{i:D4}", Start.AddDays(-firstUploadDaysAgo).AddMinutes(i), 10))]);

    public static CohortChannel Candidate(string channelId, Guid? stratum = null, DateTimeOffset? firstFoundAt = null) => new()
    {
        ChannelId = channelId, StratumFormatId = stratum ?? StratumA, FirstFoundAt = firstFoundAt ?? Start.AddHours(-1),
        Status = CohortStatus.Candidate, Source = DataSource.Fixture,
    };

    public void Seed(params object[] rows)
    {
        using var db = Factory.CreateDbContext();
        db.AddRange(rows);
        db.SaveChanges();
    }

    public void SeedCandidates(SyntheticWorld world, Guid? stratum = null) =>
        Seed([.. world.Channels.Select(c => Candidate(c.ChannelId, stratum))]);

    public FixturePublicChannelDataSource Fixture(SyntheticWorld world) => new(world, Clock);

    public MeteredPublicChannelDataSource Metered(IPublicChannelDataSource inner) =>
        new(inner, new QuotaGuard(Factory, Options, Clock), new PerMinutePacer(Options, Clock), NullLogger<MeteredPublicChannelDataSource>.Instance);

    public async Task<EnrolmentRunResult> RunAsync(IPublicChannelDataSource source, ApplicationDbContext? context = null)
    {
        await using var db = context ?? Factory.CreateDbContext();
        return await new EnrolmentEvaluator(db, source, Options, Clock, new EnrolmentHistoryReader(source), NullLogger<EnrolmentEvaluator>.Instance).RunAsync(default);
    }

    public List<T> All<T>() where T : class
    {
        using var db = Factory.CreateDbContext();
        return [.. db.Set<T>().AsNoTracking()];
    }

    public CohortChannel Row(string channelId) => All<CohortChannel>().Single(c => c.ChannelId == channelId);

    public List<EnrolmentDecision> Decisions(string channelId)
    {
        var id = Row(channelId).Id;
        return [.. All<EnrolmentDecision>().Where(d => d.CohortChannelId == id).OrderBy(d => d.DecidedAt)];
    }
}
