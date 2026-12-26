using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The one place an enrolled channel's existence observation is applied, by tracking and by the sweep. Two
// counted misses vanish the channel and every one of its videos in one save, or nothing at all, so a failed
// save can't leave a half-vanished channel or count a miss the next run would count again.
public class ChannelVanishRuleTests
{
    private static readonly TrackingThresholds T = new FormatPredictorTrackingOptions().ToThresholds();
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 19, 0, 0, TimeSpan.Zero); // 11:00 Pacific
    private readonly InMemoryContextFactory _factory = new();

    private sealed class ThrowWhenChannelChanged : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<CohortChannel>().Any(e => e.State == EntityState.Modified)
                ? throw new InvalidOperationException("simulated channel vanish save failure")
                : ValueTask.FromResult(result);
    }

    private sealed class CountSaves : SaveChangesInterceptor
    {
        public int Saves { get; private set; }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Saves++;
            return ValueTask.FromResult(result);
        }
    }

    private CohortChannel SeedChannel(params object[] rows)
    {
        var channel = new CohortChannel
        {
            ChannelId = $"FIXTURE_UC{Guid.NewGuid():N}", StratumFormatId = Guid.NewGuid(), FirstFoundAt = Start.AddDays(-30),
            Status = CohortStatus.Enrolled, EnrolledAt = Start.AddDays(-20), Source = DataSource.Fixture,
        };
        using var db = _factory.CreateDbContext();
        db.Add(channel);
        db.AddRange(rows);
        db.SaveChanges();
        return channel;
    }

    private void Seed(params object[] rows)
    {
        using var db = _factory.CreateDbContext();
        db.AddRange(rows);
        db.SaveChanges();
    }

    private static CohortVideo Video(Guid channelId, VideoTrackingStatus status = VideoTrackingStatus.Tracking) => new()
    {
        VideoId = $"FIXTURE_v{Guid.NewGuid():N}", CohortChannelId = channelId, FirstSeenAt = Start.AddDays(-5),
        SettleBy = Start.AddDays(11), EarlySettleBy = Start.AddDays(4), Status = status, Source = DataSource.Fixture,
    };

    private async Task<ChannelCheckOutcome> ApplyAsync(Guid channelId, ChannelObservation observation, DateTimeOffset now,
        SaveChangesInterceptor? interceptor = null)
    {
        await using var db = interceptor is null
            ? _factory.CreateDbContext()
            : _factory.CreateDbContext(b => b.AddInterceptors(interceptor));
        var outcome = await new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance)
            .ApplyAsync(channelId, observation, T, now, default);
        Assert.Empty(db.ChangeTracker.Entries());
        return outcome;
    }

    private List<T> All<T>() where T : class
    {
        using var db = _factory.CreateDbContext();
        return [.. db.Set<T>().AsNoTracking()];
    }

    private CohortChannelTracking Tracking(Guid channelId) => All<CohortChannelTracking>().Single(t => t.CohortChannelId == channelId);

    [Fact]
    public async Task Apply_Returned_ClearsMarkerAndMisses_SetsCheckDay()
    {
        var channel = SeedChannel();
        var lastMiss = Start.AddDays(-1);
        Seed(new CohortChannelTracking
        {
            CohortChannelId = channel.Id, StartedAt = Start.AddDays(-10), Source = DataSource.Fixture,
            AbsentSince = lastMiss, ConsecutiveMisses = 1, LastMissAt = lastMiss,
        });

        Assert.Equal(ChannelCheckOutcome.Seen, await ApplyAsync(channel.Id, ChannelObservation.Returned, Start));

        var tracking = Tracking(channel.Id);
        Assert.Null(tracking.AbsentSince);
        Assert.Equal(0, tracking.ConsecutiveMisses);
        Assert.Equal(lastMiss, tracking.LastMissAt);
        Assert.Equal(QuotaDay.For(Start), tracking.LastChannelCheckOn);
        Assert.Equal(Start, All<CohortChannel>().Single().LastConfirmedAt);
    }

    [Fact]
    public async Task Apply_FirstOmission_CountsMiss_SetsAbsentSince()
    {
        var channel = SeedChannel();

        Assert.Equal(ChannelCheckOutcome.MissCounted, await ApplyAsync(channel.Id, ChannelObservation.Omitted, Start));

        var tracking = Tracking(channel.Id);
        Assert.Equal((1, Start, Start), (tracking.ConsecutiveMisses, tracking.LastMissAt, tracking.AbsentSince));
        Assert.Equal(QuotaDay.For(Start), tracking.LastChannelCheckOn);
        Assert.Equal(CohortStatus.Enrolled, All<CohortChannel>().Single().Status);
    }

    [Fact]
    public async Task Apply_SecondOmissionSameDay_NotCounted()
    {
        var channel = SeedChannel();
        await ApplyAsync(channel.Id, ChannelObservation.Omitted, Start);

        Assert.Equal(ChannelCheckOutcome.MissNotCounted,
            await ApplyAsync(channel.Id, ChannelObservation.Omitted, Start.AddHours(6)));

        var tracking = Tracking(channel.Id);
        Assert.Equal((1, Start, Start), (tracking.ConsecutiveMisses, tracking.LastMissAt, tracking.AbsentSince));
        Assert.Equal(CohortStatus.Enrolled, All<CohortChannel>().Single().Status);
    }

    [Fact]
    public async Task Apply_SecondCountedOmission_ChannelAndVideosVanishedInOneSave()
    {
        var channel = SeedChannel();
        var tracked = Video(channel.Id);
        var finished = Video(channel.Id, VideoTrackingStatus.Finished);
        var gone = Video(channel.Id, VideoTrackingStatus.Vanished);
        gone.AbsentSince = Start.AddDays(-3);
        gone.VanishedAt = Start.AddDays(-2);
        var other = Video(Guid.NewGuid());
        Seed(tracked, finished, gone, other);
        await ApplyAsync(channel.Id, ChannelObservation.Omitted, Start);
        var now = Start.AddDays(1);
        var saves = new CountSaves();

        Assert.Equal(ChannelCheckOutcome.Vanished, await ApplyAsync(channel.Id, ChannelObservation.Omitted, now, saves));

        Assert.Equal(1, saves.Saves);
        Assert.Equal(CohortStatus.Vanished, All<CohortChannel>().Single().Status);
        var tracking = Tracking(channel.Id);
        Assert.Equal((2, now, Start, now), (tracking.ConsecutiveMisses, tracking.LastMissAt, tracking.AbsentSince, tracking.WindowClosedAt));
        Assert.Equal(QuotaDay.For(now), tracking.LastChannelCheckOn);
        var videos = All<CohortVideo>().ToDictionary(v => v.Id);
        foreach (var id in new[] { tracked.Id, finished.Id })
        {
            Assert.Equal((VideoTrackingStatus.Vanished, now, Start), (videos[id].Status, videos[id].VanishedAt, videos[id].AbsentSince));
        }

        Assert.Equal((Start.AddDays(-2), Start.AddDays(-3)), (videos[gone.Id].VanishedAt, videos[gone.Id].AbsentSince));
        Assert.Equal(VideoTrackingStatus.Tracking, videos[other.Id].Status);
        Assert.Empty(All<CohortVideoOutcome>());
    }

    [Fact]
    public async Task Apply_VanishSaveFails_NothingApplied_NoMissCounted()
    {
        var channel = SeedChannel();
        Seed(Video(channel.Id), Video(channel.Id));
        await ApplyAsync(channel.Id, ChannelObservation.Omitted, Start);

        var outcome = await ApplyAsync(channel.Id, ChannelObservation.Omitted, Start.AddDays(1), new ThrowWhenChannelChanged());

        Assert.Equal(ChannelCheckOutcome.SaveFailed, outcome);
        Assert.Equal(CohortStatus.Enrolled, All<CohortChannel>().Single().Status);
        var tracking = Tracking(channel.Id);
        Assert.Equal((1, Start, QuotaDay.For(Start)), (tracking.ConsecutiveMisses, tracking.LastMissAt, tracking.LastChannelCheckOn));
        Assert.Null(tracking.WindowClosedAt);
        Assert.All(All<CohortVideo>(), v => Assert.Equal((VideoTrackingStatus.Tracking, (DateTimeOffset?)null), (v.Status, v.VanishedAt)));
    }

    [Fact]
    public async Task GetOrAddTracking_CreatesOnce_StartedAtNow()
    {
        var seeded = SeedChannel();
        await using (var db = _factory.CreateDbContext())
        {
            var rule = new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance);
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == seeded.Id);
            var first = await rule.GetOrAddTrackingAsync(channel, Start, default);
            Assert.Same(first, await rule.GetOrAddTrackingAsync(channel, Start.AddHours(1), default));
            await db.SaveChangesAsync();
        }

        await using (var db = _factory.CreateDbContext())
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == seeded.Id);
            var again = await new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance)
                .GetOrAddTrackingAsync(channel, Start.AddDays(2), default);
            Assert.Equal(Start, again.StartedAt);
        }

        var tracking = Assert.Single(All<CohortChannelTracking>());
        Assert.Equal((seeded.Id, Start, DataSource.Fixture), (tracking.CohortChannelId, tracking.StartedAt, tracking.Source));
    }
}
