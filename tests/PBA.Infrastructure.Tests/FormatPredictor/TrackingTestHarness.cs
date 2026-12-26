using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Shared set-up for the tracking step tests: one InMemory store, a clock, approved options, hand-built fixture
/// worlds, and a step built fresh for each pass on one context shared with its settler and vanish rule (as
/// the collector does, one scope per pass).
/// </summary>
internal sealed class TrackingTestHarness
{
    public static readonly DateTimeOffset Start = new(2026, 12, 1, 19, 0, 0, TimeSpan.Zero); // 11:00 Pacific
    public static readonly Guid Stratum = new("aaaaaaaa-0000-0000-0000-000000000016");

    public TrackingTestHarness() => Configure();

    public InMemoryContextFactory Factory { get; } = new();
    public TestClock Clock { get; } = new(Start);
    public TestOptionsMonitor<FormatPredictorOptions> Options { get; } = new(new FormatPredictorOptions());
    public TrackingThresholds T => Options.CurrentValue.Tracking.ToThresholds();

    public void Configure(FormatPredictorTrackingOptions? tracking = null, FormatPredictorQuotaOptions? quota = null) =>
        Options.CurrentValue = new FormatPredictorOptions
        {
            Enabled = true, DerivedMetricsApproved = true, ApprovalReference = "TEST-APPROVAL",
            Tracking = tracking ?? new FormatPredictorTrackingOptions(),
            Quota = quota ?? new FormatPredictorQuotaOptions(),
        };

    public static SyntheticVideo Video(string id, DateTimeOffset publishedAt, long views = 10_000) =>
        new($"FIXTURE_v{id}", publishedAt, views);

    public static SyntheticChannel Channel(string id, params SyntheticVideo[] uploads) => new(
        $"FIXTURE_UC{id}", $"FIXTURE_UU{id}", Start.AddDays(-400), 100, ["q"], null, uploads);

    public static SyntheticWorld World(params SyntheticChannel[] channels) => SyntheticWorld.FromChannels(channels);

    /// <summary>Seeds an enrolled channel plus its metadata row with the world's uploads playlist ID.</summary>
    public CohortChannel EnrolledChannel(SyntheticWorld world, string channelId, DateTimeOffset enrolledAt)
    {
        var synthetic = world.FindChannel(channelId) ?? throw new ArgumentException($"{channelId} is not in the world");
        var channel = new CohortChannel
        {
            ChannelId = channelId, StratumFormatId = Stratum, FirstFoundAt = enrolledAt.AddDays(-1), Status = CohortStatus.Enrolled,
            EnrolledAt = enrolledAt, Source = DataSource.Fixture,
        };
        Seed(channel, new CohortChannelMetadata
        {
            CohortChannelId = channel.Id, AccountCreatedAt = synthetic.AccountCreatedAt,
            UploadsPlaylistId = synthetic.UploadsPlaylistId, RefreshedAt = enrolledAt, Source = DataSource.Fixture,
        });
        return channel;
    }

    /// <summary>Seeds a tracked video of the channel with deadlines from its publish time.</summary>
    public CohortVideo TrackedVideo(CohortChannel channel, SyntheticVideo synthetic, DateTimeOffset? firstSeenAt = null)
    {
        var video = new CohortVideo
        {
            VideoId = synthetic.VideoId, CohortChannelId = channel.Id, FirstSeenAt = firstSeenAt ?? synthetic.PublishedAt,
            Status = VideoTrackingStatus.Tracking, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(video, synthetic.PublishedAt + synthetic.ListedPublishSkew, T);
        Seed(video);
        return video;
    }

    public void Seed(params object[] rows)
    {
        using var db = Factory.CreateDbContext();
        db.AddRange(rows);
        db.SaveChanges();
    }

    public void Update<T>(Func<ApplicationDbContext, T> find, Action<T> change)
    {
        using var db = Factory.CreateDbContext();
        change(find(db));
        db.SaveChanges();
    }

    public FixturePublicChannelDataSource Fixture(SyntheticWorld world, FixtureSourceBehaviour? behaviour = null) =>
        new(world, Clock, behaviour);

    public MeteredPublicChannelDataSource Metered(IPublicChannelDataSource inner) =>
        new(inner, new QuotaGuard(Factory, Options, Clock), new PerMinutePacer(Options, Clock, (wait, _) =>
        {
            Clock.Advance(wait);
            return Task.CompletedTask;
        }), NullLogger<MeteredPublicChannelDataSource>.Instance);

    public async Task<TrackingRunResult> RunAsync(IPublicChannelDataSource source, ApplicationDbContext? context = null)
    {
        await using var db = context ?? Factory.CreateDbContext();
        var step = new TrackingStep(db, source, new VideoSettler(db),
            new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance), Options, Clock, NullLogger<TrackingStep>.Instance);
        return await step.RunAsync(default);
    }

    public Task<TrackingRunResult> RunAsync(IPublicChannelDataSource source, SaveChangesInterceptor interceptor) =>
        RunAsync(source, Factory.CreateDbContext(b => b.AddInterceptors(interceptor)));

    /// <summary>One pass per day for the given number of days, 24 h apart, skipping the listed pass indexes.
    /// The clock ends one day past the last pass.</summary>
    public async Task<List<TrackingRunResult>> PassDaily(Func<IPublicChannelDataSource> source, int days,
        IReadOnlySet<int>? skip = null)
    {
        var results = new List<TrackingRunResult>();
        for (var day = 0; day < days; day++)
        {
            if (skip is null || !skip.Contains(day))
            {
                results.Add(await RunAsync(source()));
            }

            Clock.Advance(TimeSpan.FromDays(1));
        }

        return results;
    }

    public List<T> All<T>() where T : class
    {
        using var db = Factory.CreateDbContext();
        return [.. db.Set<T>().AsNoTracking()];
    }

    public CohortVideo Video(string videoId) => All<CohortVideo>().Single(v => v.VideoId == videoId);

    public CohortVideoOutcome? Outcome(string videoId, int day)
    {
        var id = Video(videoId).Id;
        return All<CohortVideoOutcome>().SingleOrDefault(o => o.CohortVideoId == id && o.Day == day);
    }

    public List<CohortVideoSnapshot> Snapshots(string videoId)
    {
        var id = Video(videoId).Id;
        return [.. All<CohortVideoSnapshot>().Where(s => s.CohortVideoId == id).OrderBy(s => s.CapturedAt)];
    }

    public CohortChannel ChannelRow(string channelId) => All<CohortChannel>().Single(c => c.ChannelId == channelId);

    public CohortChannelTracking? Tracking(string channelId)
    {
        var id = ChannelRow(channelId).Id;
        return All<CohortChannelTracking>().SingleOrDefault(t => t.CohortChannelId == id);
    }
}
