using Microsoft.Extensions.Logging.Abstractions;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.EnrolmentTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Who joins the sample must not depend on views. Discovery and enrolment are proved blind by construction (the
// only methods that carry views throw); the whole collector, tracking included, is proved blind by running two
// worlds that differ only in views and comparing everything but the readings.
public class ViewBlindnessPassTests
{
    private const int WorldSeed = 20260715;
    private static readonly string[] Queries = ["alpha", "beta", "gamma"];

    private static SyntheticWorld WorldA() => SyntheticWorld.Generate(new SyntheticWorldSpec
    {
        Seed = WorldSeed, Anchor = Start, Queries = Queries, ChannelCount = 60, UploadHorizonDays = 60,
        AccountAgeDays = (10, 60), MaxFirstUploadDelayDays = 20, UploadCount = (0, 12),
    });

    private static FormatDefinition Format() => new()
    {
        Key = "blind", Name = "blind", Description = "blind", IsActive = true, CreatedAt = Start, SearchQueries = Queries,
    };

    [Fact]
    public async Task DiscoveryAndEnrolment_NeverCallVideoMethods()
    {
        var h = new EnrolmentTestHarness();
        h.Seed(Format());
        var source = new VideoMethodsForbiddenSource(h.Fixture(WorldA()));

        for (var pass = 0; pass < 10; pass++)
        {
            await using (var db = h.Factory.CreateDbContext())
            {
                await new DiscoveryStep(db, source, h.Options, h.Clock, NullLogger<DiscoveryStep>.Instance).RunAsync(default);
            }

            await h.RunAsync(source);
            h.Clock.Advance(TimeSpan.FromDays(1));
        }

        Assert.Equal(0, source.VideoCalls);
        Assert.Contains(h.All<CohortChannel>(), c => c.Status == CohortStatus.Enrolled);
    }

    [Fact]
    public async Task Enrolment_TwoWorldsDifferingOnlyInViews_IdenticalDecisions_DifferentReadings()
    {
        var worldA = WorldA();
        var worldB = worldA.WithScaledViews(977, zeroFraction: 0.2);

        var a = await RunWorldAsync(worldA);
        var b = await RunWorldAsync(worldB);

        Assert.Contains(a.Channels, c => c.Status == CohortStatus.Enrolled);
        Assert.Contains(a.Videos, v => a.Channels.Any(c => c.EnrolledAt is { } at && v.ChannelId == c.ChannelId && v.FirstSeenAt > at));
        Assert.Contains(a.Outcomes, o => o.Day == a.ReadingDay && o.Status == ReadingStatus.OnTime);
        Assert.Contains(a.Log, e => e.StartsWith("stats:", StringComparison.Ordinal));

        Assert.Equal(a.Channels, b.Channels);
        Assert.Equal(a.Decisions, b.Decisions);
        Assert.Contains(a.ChannelFacts, f => f.StartsWith("snapshot", StringComparison.Ordinal));
        Assert.Equal(a.ChannelFacts, b.ChannelFacts);
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(a.Videos, b.Videos);
        Assert.Equal(a.Outcomes, b.Outcomes);
        Assert.Contains(a.Views, x => b.Views.TryGetValue(x.Key, out var other) && other != x.Value);
    }

    private static async Task<WorldRun> RunWorldAsync(SyntheticWorld world)
    {
        await using var h = new CollectorPassHarness(world);
        h.Seed(Format());
        await h.PassAsync();
        await h.PassDailyAsync(44);
        return WorldRun.From(h);
    }

    private sealed record ChannelRow(string ChannelId, CohortStatus Status, DateTimeOffset? EnrolledAt, int EvaluationCount);

    private sealed record VideoRow(string ChannelId, string VideoId, VideoTrackingStatus Status, DateTimeOffset FirstSeenAt,
        DateTimeOffset SettleBy, DateTimeOffset EarlySettleBy, DateTimeOffset? VanishedAt);

    private sealed record OutcomeRow(string VideoId, int Day, ReadingStatus Status, double? AgeHours);

    // ChannelFacts: every stored channel snapshot and metadata row, the facts enrolment and the sweep read.
    private sealed record WorldRun(List<ChannelRow> Channels, List<string> Decisions, List<string> ChannelFacts,
        IReadOnlyList<string> Log,
        List<VideoRow> Videos, List<OutcomeRow> Outcomes, Dictionary<(string, DateOnly), long> Views, int ReadingDay)
    {
        public static WorldRun From(CollectorPassHarness h)
        {
            var channels = h.All<CohortChannel>();
            var channelOf = channels.ToDictionary(c => c.Id, c => c.ChannelId);
            var videos = h.All<CohortVideo>();
            var videoOf = videos.ToDictionary(v => v.Id, v => v.VideoId);
            return new WorldRun(
                [.. channels.Select(c => new ChannelRow(c.ChannelId, c.Status, c.EnrolledAt, c.EvaluationCount))
                    .OrderBy(c => c.ChannelId, StringComparer.Ordinal)],
                [.. h.All<EnrolmentDecision>().OrderBy(d => d.DecidedAt).ThenBy(d => channelOf[d.CohortChannelId], StringComparer.Ordinal)
                    .Select(d => $"{channelOf[d.CohortChannelId]} {d.Outcome} {d.DecidedAt:O} "
                        + string.Join(",", d.Reasons.Select(r => $"{r.Rule}:{r.Result}")))],
                [.. h.All<CohortChannelSnapshot>().Select(x => $"snapshot {channelOf[x.CohortChannelId]} {x.CapturedOn} "
                        + $"{x.Subscribers} {x.VideoCount} {x.CapturedAt:O}")
                    .Concat(h.All<CohortChannelMetadata>().Select(m => $"metadata {channelOf[m.CohortChannelId]} "
                        + $"{m.AccountCreatedAt:O} {m.UploadsPlaylistId} {m.RefreshedAt:O}"))
                    .Order(StringComparer.Ordinal)],
                h.Recording.Log,
                [.. videos.Select(v => new VideoRow(channelOf[v.CohortChannelId], v.VideoId, v.Status, v.FirstSeenAt, v.SettleBy,
                    v.EarlySettleBy, v.VanishedAt)).OrderBy(v => v.VideoId, StringComparer.Ordinal)],
                [.. h.All<CohortVideoOutcome>().Select(o => new OutcomeRow(videoOf[o.CohortVideoId], o.Day, o.Status, o.AgeHours))
                    .OrderBy(o => o.VideoId, StringComparer.Ordinal).ThenBy(o => o.Day)],
                h.All<CohortVideoSnapshot>().ToDictionary(s => (videoOf[s.CohortVideoId], s.CapturedOn), s => s.Views),
                h.Options.CurrentValue.Tracking.ToThresholds().ReadingDay);
        }
    }
}
