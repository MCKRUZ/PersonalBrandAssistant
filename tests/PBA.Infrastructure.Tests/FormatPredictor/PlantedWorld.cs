using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Results;
using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Slice 5's full-pipeline world: six formats with planted success rates, run through whole collector windows in
/// approved mode, then read back through the results query. Shared by the pipeline test and the screenshot helper.
/// </summary>
internal static class PlantedWorld
{
    public const int StratumTarget = 60;
    public const long Level = 10_000;
    public const int ChannelCount = 420;

    /// <summary>After the last default view-count change, so no window crosses one.</summary>
    public static readonly DateTimeOffset Start = new(2026, 11, 20, 20, 0, 0, TimeSpan.Zero);

    /// <summary>A shorter window than production's 60 days keeps the run near three minutes; it is still whole windows.</summary>
    public const int ObservationDays = 30;

    /// <summary>Daily passes after the first: every result is due 48 days (window, grace, day 14, tolerance) after
    /// enrolment, and one more day keeps the page clear of channels still running.</summary>
    public const int Days = 49;

    public static readonly string[] Queries = ["plantq0", "plantq1", "plantq2", "plantq3", "plantq4", "plantq5"];

    public static SyntheticWorld Generate(int seed, IReadOnlyList<double> rates, DateTimeOffset? start = null) =>
        SyntheticWorld.Generate(new SyntheticWorldSpec
    {
        Seed = seed, Anchor = start ?? Start, Queries = Queries, ChannelCount = ChannelCount,
        ExtraQueryProbability = 0, HiddenSubscriberFraction = 0.05, Subscribers = (1, 30_000), MadeForKidsFraction = 0,
        Planted = new PlantedOutcomeSpec { SuccessRates = rates, Level = Level, WindowSpanDays = ObservationDays - 5 },
    });

    public static string FormatKey(string query) => $"planted-{Array.IndexOf(Queries, query)}";

    public static IReadOnlyList<FormatDefinition> Formats(DateTimeOffset createdAt) => [.. Queries.Select((q, i) => new FormatDefinition
    {
        Key = FormatKey(q), Name = $"Planted {i}", Description = q, IsActive = true,
        CreatedAt = createdAt, SearchQueries = [q], AiFeasibility = 5 - (i % 3), WorkPerVideo = 1 + (i % 4),
    })];

    /// <summary>Runs the collector from the anchor until every result is due. The start must be the world's anchor.</summary>
    public static async Task<CollectorPassHarness> RunAsync(SyntheticWorld world,
        IDbContextFactory<ApplicationDbContext>? factory = null, int days = Days, DateTimeOffset? start = null)
    {
        var h = new CollectorPassHarness(world, factory, start ?? Start, new FixtureSourceBehaviour
        {
            StatsWithheldVideoIds = world.PlantedMissingVideoIds(),
        }, new PlantedVideoLabeller(world));
        h.Configure(new FormatPredictorTrackingOptions { ObservationDays = ObservationDays },
            enrolment: new FormatPredictorEnrolmentOptions { StratumTarget = StratumTarget },
            labelling: new FormatPredictorLabellingOptions { Enabled = true, DelayMs = 0 });
        h.Seed([.. Formats(start ?? Start)]);
        await h.PassAsync();
        await h.PassDailyAsync(days);
        return h;
    }

    public static async Task<FormatPredictorResultsDto> ResultsAsync(CollectorPassHarness h)
    {
        await using var db = h.Factory.CreateDbContext();
        var result = await new GetFormatPredictorResults.Handler(db, new FormatPredictorSettingsReader(h.Options, h.Clock))
            .Handle(new GetFormatPredictorResults.Query(), CancellationToken.None);
        return result.Value!;
    }

    /// <summary>Visible subscribers under the cap: the channels that take a format slot at first sight.</summary>
    public static bool Eligible(SyntheticChannel c) => c.Subscribers is { } s && s < new FormatPredictorEnrolmentOptions().SubscriberCapAtFirstSight;
}
