using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 8 plan, sections 3, 4 and 8, end to end on Postgres through the production collector: a planted study runs
// until results are due, the owner registers channels that have never posted, and the passes carry on until their
// results are due. Registration must lock the figures the results page shows, each channel must get the ending the
// outcome rule gives it (a channel that never posts is "never started", not poorly watched), and no row may carry a
// source that disagrees with the channel it is about.
[Trait("Category", "Slow")]
public sealed class OwnerPlantedRunTests : IAsyncLifetime
{
    private const int StudyChannels = 120;
    private const long Level = 10_000;

    // Phase 1 ends when every study result is due; owner videos start two days after registration.
    private static readonly DateTimeOffset Registered = PlantedWorld.Start.AddDays(PlantedWorld.Days);

    private readonly ChannelAnalyticsDbFixture _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    private sealed record OwnerCase(string Id, IReadOnlyList<SyntheticVideo> Videos, DateTimeOffset? VanishedAt,
        OwnerEnding At1k, OwnerEnding At10k, OwnerEnding At100k, bool StoppedPosting);

    private static SyntheticVideo Video(string id, int day, long views, DateTimeOffset? vanishedAt = null) =>
        new($"FIXTURE_v{id}{day}", Registered.AddDays(day), views) { VanishedAt = vanishedAt };

    // Each ending worked out by hand from ChannelOutcomeRule. Views follow 1 - e^(-age/3 days), so 60,000 passes
    // 10,000 within a day and never reaches 100,000. Videos removed before day 14 settle as not reached.
    private static readonly OwnerCase[] Cases =
    [
        new("FIXTURE_UCownsuccess", [Video("s", 2, 60_000), Video("s", 5, 60_000), Video("s", 8, 60_000), Video("s", 11, 60_000)], null,
            OwnerEnding.Success, OwnerEnding.Success, OwnerEnding.Failure, false),
        new("FIXTURE_UCownfailure", [Video("f", 2, 300), Video("f", 5, 300), Video("f", 8, 300), Video("f", 11, 300)], null,
            OwnerEnding.Failure, OwnerEnding.Failure, OwnerEnding.Failure, false),
        new("FIXTURE_UCownnever", [], null, OwnerEnding.NeverStarted, OwnerEnding.NeverStarted, OwnerEnding.NeverStarted, true),
        new("FIXTURE_UCownquit", [Video("q", 2, 60_000)], null, OwnerEnding.Success, OwnerEnding.Success, OwnerEnding.Failure, true),
        new("FIXTURE_UCownvanish", [Video("v", 2, 60_000, Registered.AddDays(8)), Video("v", 4, 60_000, Registered.AddDays(8))],
            Registered.AddDays(8), OwnerEnding.Failure, OwnerEnding.Failure, OwnerEnding.Failure, true),
    ];

    private const string PostedId = "FIXTURE_UCownposted";

    private static SyntheticWorld World(bool withOwners = true)
    {
        var study = SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = 5508, Anchor = PlantedWorld.Start, Queries = PlantedWorld.Queries, ChannelCount = StudyChannels,
            ExtraQueryProbability = 0, HiddenSubscriberFraction = 0.05, Subscribers = (1, 30_000), MadeForKidsFraction = 0,
            Planted = new PlantedOutcomeSpec
            {
                SuccessRates = [0.4, 0.2, 0.2, 0.2, 0.2, 0.2], Level = Level, WindowSpanDays = PlantedWorld.ObservationDays - 5,
            },
        });
        if (!withOwners)
        {
            return study;
        }

        // Owner channels search under the first format's query, so discovery finds them once they post. The posted
        // channel answers no query the study searches, so it stays out of the study and registration sees its video.
        return study.WithChannels([
            .. Cases.Select(c => new SyntheticChannel(c.Id, c.Id.Replace("_UC", "_UU"), PlantedWorld.Start.AddDays(-30), 0,
                [PlantedWorld.Queries[0]], c.VanishedAt, c.Videos)),
            new SyntheticChannel(PostedId, "FIXTURE_UUownposted", PlantedWorld.Start.AddDays(-30), 0, ["unsearched"], null,
                [new SyntheticVideo("FIXTURE_vposted", Registered.AddDays(-3), 500)]),
        ]);
    }

    private static CollectorPassHarness Harness(SyntheticWorld world, ChannelAnalyticsDbFixture database)
    {
        var h = new CollectorPassHarness(world, new PostgresContextFactory(database.Options), PlantedWorld.Start,
            new FixtureSourceBehaviour { StatsWithheldVideoIds = world.PlantedMissingVideoIds() }, new PlantedVideoLabeller(world));
        // The target is above every format's channel count, so no format fills and discovery searches every day.
        h.Configure(new FormatPredictorTrackingOptions { ObservationDays = PlantedWorld.ObservationDays },
            enrolment: new FormatPredictorEnrolmentOptions { StratumTarget = StudyChannels },
            labelling: new FormatPredictorLabellingOptions { Enabled = true, DelayMs = 0 });
        h.Seed([.. PlantedWorld.Formats(PlantedWorld.Start)]);
        return h;
    }

    [Fact]
    public async Task OwnerChannels_RegisteredMidStudy_LockTheResultsPage_GetTheirEndings_AndWriteOnlyOwnerRows()
    {
        var world = World();
        await using var h = Harness(world, _database);
        await h.PassAsync();
        await h.PassDailyAsync(PlantedWorld.Days);

        var format = h.All<FormatDefinition>().Single(f => f.Key == PlantedWorld.FormatKey(PlantedWorld.Queries[0]));
        await RefusalsAsync(h, format.Id);
        foreach (var c in Cases)
        {
            var registered = await RegisterAsync(h, c.Id, format.Id);
            Assert.True(registered.IsSuccess, $"{c.Id}: {string.Join("; ", registered.Errors)}");
        }

        await LockedFiguresMatchThePageAsync(h, format.Id);
        await h.PassDailyAsync(PlantedWorld.Days);

        // Writes first: a row under the wrong source would also skew the endings, and this names the table.
        Writes(h);
        await EndingsAsync(h);
        await SameStudyAsWithoutOwnersAsync(h);
    }

    // Plan section 3, "every output", for the collector's planted world: the same study run with no owner channel at
    // all must show the same study pages and keep the same number of study rows in every table.
    private static async Task SameStudyAsWithoutOwnersAsync(CollectorPassHarness owned)
    {
        var database = new ChannelAnalyticsDbFixture();
        await database.InitializeAsync();
        try
        {
            await using var twin = Harness(World(withOwners: false), database);
            await twin.PassAsync();
            await twin.PassDailyAsync(PlantedWorld.Days * 2);
            Assert.Equal(owned.Clock.GetUtcNow(), twin.Clock.GetUtcNow());

            Assert.Equal(await StudyPagesAsync(twin), await StudyPagesAsync(owned));
            using var a = owned.Factory.CreateDbContext();
            using var b = twin.Factory.CreateDbContext();
            Assert.Equal(StudyRows(b), StudyRows(a));
        }
        finally
        {
            await database.DisposeAsync();
        }
    }

    // The owner's reads spend the same daily quota, so their ledger rows (owner steps, and registration with no step) are
    // expected under the shared source; the study steps' own ledger rows must match.
    private static IReadOnlyList<KeyValuePair<string, int>> StudyRows(PBA.Infrastructure.Data.ApplicationDbContext db)
    {
        string[] ownerSteps = [Application.Common.Interfaces.CollectorStepNames.OwnerTracking,
            Application.Common.Interfaces.CollectorStepNames.OwnerExistenceSweep, Application.Common.Interfaces.CollectorStepNames.OwnerScoring];
        var rows = OwnerWriteAudit.Run(db).StudyRowsByTable.ToDictionary(x => x.Key, x => x.Value);
        rows[nameof(QuotaLedgerEntry)] = db.QuotaLedgerEntries.AsNoTracking().Count(e => e.Step != null && !ownerSteps.Contains(e.Step));
        return [.. rows.OrderBy(x => x.Key, StringComparer.Ordinal)];
    }

    private static readonly System.Text.RegularExpressions.Regex Guids =
        new("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    // Each run makes its own row IDs, so a format ID becomes the format's key and any other ID becomes "id".
    private static async Task<IReadOnlyList<string>> StudyPagesAsync(CollectorPassHarness h)
    {
        await using var db = h.Factory.CreateDbContext();
        var keys = await db.FormatDefinitions.AsNoTracking().ToDictionaryAsync(f => f.Id.ToString(), f => f.Key);
        var reader = new FormatPredictorSettingsReader(h.Options, h.Clock);
        var pages = new List<object>();
        foreach (var level in new long[] { 1_000, 10_000, 100_000 })
        {
            pages.Add((await new GetFormatPredictorResults.Handler(db, reader).Handle(new GetFormatPredictorResults.Query(level, null),
                CancellationToken.None)).Value!);
        }

        pages.Add((await new Application.Features.FormatPredictor.Models.GetFormatPredictorModels.Handler(db, reader)
            .Handle(new Application.Features.FormatPredictor.Models.GetFormatPredictorModels.Query(), CancellationToken.None)).Value!);
        return [.. pages.Select(p => Guids.Replace(System.Text.Json.JsonSerializer.Serialize(p, p.GetType(), Json),
            m => keys.GetValueOrDefault(m.Value.ToLowerInvariant(), "id")))];
    }

    private static async Task<Result<Application.Features.FormatPredictor.Dtos.OwnerChannelDto>> RegisterAsync(
        CollectorPassHarness h, string channelId, Guid formatId)
    {
        await using var db = h.Factory.CreateDbContext();
        return await new RegisterOwnerChannel.Handler(db, new FormatPredictorSettingsReader(h.Options, h.Clock), h.Recording)
            .Handle(new RegisterOwnerChannel.Command(channelId, formatId, OwnerPlannedLength.Long), CancellationToken.None);
    }

    private static async Task RefusalsAsync(CollectorPassHarness h, Guid formatId)
    {
        var posted = await RegisterAsync(h, PostedId, formatId);
        Assert.Equal((ResultFailureType.Conflict, OwnerWording.HasPosted), (posted.FailureType, Assert.Single(posted.Errors)));

        var study = h.All<CohortChannel>().First(c => c.Status == CohortStatus.Enrolled);
        var inStudy = await RegisterAsync(h, study.ChannelId, formatId);
        Assert.Equal((ResultFailureType.Conflict, OwnerWording.InStudy), (inStudy.FailureType, Assert.Single(inStudy.Errors)));
        Assert.Empty(h.All<OwnerPrediction>());
    }

    // Each level the owner sees must be the results page's own row for the format, in the epoch the figure names.
    private static async Task LockedFiguresMatchThePageAsync(CollectorPassHarness h, Guid formatId)
    {
        var predictions = h.All<OwnerPrediction>();
        Assert.Equal(Cases.Length * 6, predictions.Count);
        foreach (var level in new long[] { 1_000, 10_000, 100_000 })
        {
            var b1 = predictions.First(p => p.Kind == OwnerPredictionKind.B1 && p.Level == level);
            await using var db = h.Factory.CreateDbContext();
            var page = (await new GetFormatPredictorResults.Handler(db, new FormatPredictorSettingsReader(h.Options, h.Clock))
                .Handle(new GetFormatPredictorResults.Query(level, b1.Epoch), CancellationToken.None)).Value!;
            var row = page.Formats.Single(r => r.FormatId == formatId).Rates.Headline;
            Assert.True(row.N > 0, $"no resolved channel at {level}");
            Assert.All(predictions.Where(p => p.Kind == OwnerPredictionKind.B1 && p.Level == level),
                p => Assert.Equal((row.Estimate, row.Low, row.High, row.N), (p.Probability, p.Low, p.High, p.Channels)));
        }
    }

    private static async Task EndingsAsync(CollectorPassHarness h)
    {
        await using var db = h.Factory.CreateDbContext();
        var result = await new GetOwnerChannels.Handler(db, new FormatPredictorSettingsReader(h.Options, h.Clock))
            .Handle(new GetOwnerChannels.Query(), CancellationToken.None);
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        foreach (var c in Cases)
        {
            var channel = result.Value!.Channels.Single(x => x.ChannelId == c.Id);
            foreach (var (level, ending) in new[] { (1_000L, c.At1k), (10_000L, c.At10k), (100_000L, c.At100k) })
            {
                foreach (var p in channel.Predictions.Where(p => p.Level == level))
                {
                    var score = p.Score ?? throw new Xunit.Sdk.XunitException($"{c.Id} {p.Kind} {level}: not scored");
                    Assert.Equal((c.Id, level, ending.ToString(), c.StoppedPosting), (c.Id, level, score.Ending, score.StoppedPosting));
                    if (OwnerScoreRule.IsScored(ending))
                    {
                        var y = ending == OwnerEnding.Success ? 1.0 : 0.0;
                        Assert.Equal((p.Probability - y) * (p.Probability - y), score.Brier!.Value, 12);
                    }
                    else
                    {
                        Assert.Null(score.Brier);
                    }
                }
            }
        }

        Assert.Contains(result.Value!.Steps, s => s.Step == Application.Common.Interfaces.CollectorStepNames.OwnerScoring);
    }

    private static void Writes(CollectorPassHarness h)
    {
        using var db = h.Factory.CreateDbContext();
        var report = OwnerWriteAudit.Run(db);
        Assert.Empty(report.Findings);
        // An empty table can't show a leak, so the owner's rows must exist where tracking writes them.
        foreach (var table in new[] { nameof(CohortChannel), nameof(CohortChannelTracking), nameof(CohortVideo), nameof(CohortVideoOutcome) })
        {
            Assert.True(report.OwnerRowsByTable.GetValueOrDefault(table) > 0, $"no owner rows in {table}");
        }

        // Discovery searched the owner's query after they posted, so the "no study row" check above was live.
        Assert.True(report.CohortHitsForOwner > 0, "discovery never returned an owner video");
        Assert.DoesNotContain(db.CohortChannels.AsNoTracking().ToList(),
            c => Cases.Any(x => x.Id == c.ChannelId) && !c.Source.IsOwner());
    }
}
