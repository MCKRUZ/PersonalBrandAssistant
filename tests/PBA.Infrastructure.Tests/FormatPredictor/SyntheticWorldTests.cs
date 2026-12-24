using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The synthetic world is the only data any test or pre-approval run sees. It must be reproducible
// from its seed, and it must never produce an ID the database's FIXTURE_ check would reject.
public class SyntheticWorldTests
{
    private static readonly DateTimeOffset Anchor = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    private static SyntheticWorldSpec Spec(int seed) => new()
    {
        Seed = seed,
        Anchor = Anchor,
        Queries = ["faceless history", "ai news recap", "minecraft builds"],
        ChannelCount = 60,
    };

    [Fact]
    public void SyntheticWorld_SameSeed_SameChannels()
    {
        var first = SyntheticWorld.Generate(Spec(42));
        var second = SyntheticWorld.Generate(Spec(42));
        var other = SyntheticWorld.Generate(Spec(43));

        Assert.Equal(60, first.Channels.Count);
        Assert.Equal(first.Channels.Count, second.Channels.Count);
        for (var i = 0; i < first.Channels.Count; i++)
        {
            AssertSameChannel(first.Channels[i], second.Channels[i]);
        }

        // Guard against a constant world: another seed must change the traits.
        var otherTraits = other.Channels.Select(Traits).ToList();
        Assert.NotEqual(first.Channels.Select(Traits).ToList(), otherTraits);
    }

    [Fact]
    public void SyntheticWorld_AllIdsCarryFixturePrefix()
    {
        var world = SyntheticWorld.Generate(Spec(7));

        foreach (var channel in world.Channels)
        {
            Assert.StartsWith("FIXTURE_", channel.ChannelId, StringComparison.Ordinal);
            Assert.StartsWith("FIXTURE_", channel.UploadsPlaylistId, StringComparison.Ordinal);
            Assert.All(channel.Uploads,
                v => Assert.StartsWith("FIXTURE_", v.VideoId, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("UCreal", "FIXTURE_UU1", "FIXTURE_v1")]
    [InlineData("FIXTURE_UC1", "UUreal", "FIXTURE_v1")]
    [InlineData("FIXTURE_UC1", "FIXTURE_UU1", "vreal")]
    public void FromChannels_IdWithoutFixturePrefix_Throws(string channelId, string playlistId, string videoId)
    {
        var channel = new SyntheticChannel(channelId, playlistId, Anchor.AddDays(-30), 10, ["q"], null,
            [new SyntheticVideo(videoId, Anchor.AddDays(-1), 5)]);

        var ex = Assert.Throws<ArgumentException>(() => SyntheticWorld.FromChannels([channel]));
        Assert.Contains("real", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FromChannels_DuplicateVideoId_Throws()
    {
        SyntheticChannel Make(int i) => new($"FIXTURE_UC{i}", $"FIXTURE_UU{i}", Anchor.AddDays(-30), 10, ["q"],
            null, [new SyntheticVideo("FIXTURE_vsame", Anchor.AddDays(-1), 5)]);

        Assert.Throws<ArgumentException>(() => SyntheticWorld.FromChannels([Make(1), Make(2)]));
    }

    [Fact]
    public void WithScaledViews_ChangesOnlyViews()
    {
        var world = SyntheticWorld.Generate(Spec(42));
        var twin = world.WithScaledViews(viewSeed: 9, zeroFraction: 0.3);
        var twinAgain = world.WithScaledViews(viewSeed: 9, zeroFraction: 0.3);

        Assert.Equal(world.Channels.Select(Traits), twin.Channels.Select(Traits));
        var originalViews = world.Channels.SelectMany(c => c.Uploads).Select(v => v.Views).ToList();
        var twinViews = twin.Channels.SelectMany(c => c.Uploads).Select(v => v.Views).ToList();
        Assert.NotEqual(originalViews, twinViews);
        Assert.Equal(twinViews, twinAgain.Channels.SelectMany(c => c.Uploads).Select(v => v.Views));
        Assert.Contains(0L, twinViews);
    }

    [Fact]
    public void Generate_DefaultSpec_CoversEveryEnrolmentCase()
    {
        var world = SyntheticWorld.Generate(Spec(42) with { ChannelCount = 400 });
        var channels = world.Channels;

        Assert.Contains(channels, c => c.Subscribers is < 25_000);
        Assert.Contains(channels, c => c.Subscribers is >= 25_000);
        Assert.Contains(channels, c => c.Subscribers is null);
        Assert.Contains(channels, c => c.Uploads.Count < 3);
        Assert.Contains(channels, c => c.Uploads.Count > 500);
        Assert.Contains(channels, c => c.VanishedAt < Anchor);
        Assert.Contains(channels, c => c.VanishedAt > Anchor);
        Assert.Contains(channels, c => c.Queries.Count == 2);
        var firstUploads = channels.Where(c => c.Uploads.Count > 0)
            .Select(c => (c.AccountCreatedAt, First: c.Uploads.Min(v => v.PublishedAt))).ToList();
        Assert.Contains(firstUploads, f => Anchor - f.First < TimeSpan.FromDays(120));
        Assert.Contains(firstUploads, f => Anchor - f.First > TimeSpan.FromDays(120));
        Assert.Contains(firstUploads, f => f.First - f.AccountCreatedAt > TimeSpan.FromDays(365));
    }

    // Pin: slice 3 adds traits from a new random stream, so every slice 2 world must stay byte-identical. Slice 5's
    // planted results are off unless asked for (Planted is null), and then the world takes the old path untouched.
    [Fact]
    public void SyntheticWorld_Slice2WorldsUnchanged()
    {
        const string Pinned = "6BB066FE151A48B64F3B7655FBFBB2A655904A2E24391B28343D16463E301FA7";
        var world = SyntheticWorld.Generate(Spec(42) with { ChannelCount = 400, Planted = null });
        Assert.Empty(world.Planted);

        var text = string.Join("\n", world.Channels.Select(c =>
            $"{Traits(c)}|{string.Join(",", c.Uploads.Select(v => v.Views.ToString(CultureInfo.InvariantCulture)))}"));

        Assert.Equal(Pinned, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    // The new options read only the new stream, so turning them up never moves a slice 2 trait or view.
    [Fact]
    public void Generate_NewSpecOptions_LeaveSlice2FieldsUntouched()
    {
        var spec = Spec(42) with { ChannelCount = 400 };
        var baseline = SyntheticWorld.Generate(spec);
        var varied = SyntheticWorld.Generate(spec with
        {
            VideoVanishedFraction = 0.5, ShortFraction = 0.9, MadeForKidsFraction = 0.5,
        });

        Assert.Equal(baseline.Channels.Select(Traits), varied.Channels.Select(Traits));
        Assert.Equal(Videos(baseline).Select(v => v.Views), Videos(varied).Select(v => v.Views));
        Assert.NotEqual(NewTraits(baseline), NewTraits(varied));
    }

    [Fact]
    public void Generate_NewTraits_SameSeedSame_AndVaried()
    {
        var world = SyntheticWorld.Generate(Spec(42) with { ChannelCount = 400 });
        var again = SyntheticWorld.Generate(Spec(42) with { ChannelCount = 400 });
        var other = SyntheticWorld.Generate(Spec(43) with { ChannelCount = 400 });
        var videos = Videos(world);
        var tau = Spec(42).GrowthTauDays;

        Assert.Equal(NewTraits(world), NewTraits(again));
        Assert.Contains(videos, v => v.DurationSeconds <= 180);
        Assert.Contains(videos, v => v.DurationSeconds > 180);
        Assert.Contains(videos, v => v.MadeForKids);
        Assert.True(videos.Select(v => v.CategoryId).Distinct().Count() >= 3);
        Assert.All(videos, v => Assert.InRange(v.GrowthTauDays, tau.Min, tau.Max));
        Assert.NotEqual(NewTraits(world), NewTraits(other));
    }

    [Fact]
    public void Generate_VideoVanishedFraction_DefaultZero_NoneVanish_SetSomeVanish()
    {
        var spec = Spec(42) with { ChannelCount = 400 };

        var none = Videos(SyntheticWorld.Generate(spec));
        var vanishing = Videos(SyntheticWorld.Generate(spec with { VideoVanishedFraction = 0.5 }))
            .Where(v => v.VanishedAt is not null).ToList();

        Assert.DoesNotContain(none, v => v.VanishedAt is not null);
        Assert.NotEmpty(vanishing);
        Assert.All(vanishing, v =>
        {
            Assert.True(v.PublishedAt < v.VanishedAt);
            Assert.True(v.VanishedAt <= v.PublishedAt.AddDays(spec.VideoVanishWindowDays));
        });
    }

    [Fact]
    public void Generate_UploadHorizonDays_SchedulesUploadsAfterAnchor()
    {
        var spec = Spec(42) with { ChannelCount = 400 };

        var slice2 = Videos(SyntheticWorld.Generate(spec));
        var horizon = Videos(SyntheticWorld.Generate(spec with { UploadHorizonDays = 30 }));

        Assert.DoesNotContain(slice2, v => v.PublishedAt > Anchor);
        Assert.Contains(horizon, v => v.PublishedAt > Anchor);
        Assert.DoesNotContain(horizon, v => v.PublishedAt > Anchor.AddDays(30));
    }

    [Fact]
    public void SyntheticVideo_ViewsAt_FollowsGrowthCurve()
    {
        var video = new SyntheticVideo("FIXTURE_vcurve", Anchor, 10_000) { GrowthTauDays = 2 };

        Assert.Equal(0, video.ViewsAt(Anchor.AddHours(-1)));
        Assert.Equal(0, video.ViewsAt(Anchor));
        Assert.Equal(6_321, video.ViewsAt(Anchor.AddDays(2)));
        long previous = 0;
        for (var hour = 0; hour <= 30 * 24; hour++)
        {
            var views = video.ViewsAt(Anchor.AddHours(hour));
            Assert.InRange(views, previous, 10_000);
            previous = views;
        }
    }

    [Fact]
    public void WithScaledViews_ScalesFinalOnly_CurveShapeKept()
    {
        var world = SyntheticWorld.Generate(Spec(42) with { VideoVanishedFraction = 0.3, MadeForKidsFraction = 0.3 });
        var twin = world.WithScaledViews(viewSeed: 9, zeroFraction: 0.3);
        var at = Anchor.AddDays(5);

        foreach (var (original, scaled) in Videos(world).Zip(Videos(twin)))
        {
            Assert.Equal(
                (original.GrowthTauDays, original.DurationSeconds, original.MadeForKids, original.CategoryId,
                    original.Title, original.VanishedAt, original.ListedPublishSkew),
                (scaled.GrowthTauDays, scaled.DurationSeconds, scaled.MadeForKids, scaled.CategoryId,
                    scaled.Title, scaled.VanishedAt, scaled.ListedPublishSkew));
            var ageDays = (at - scaled.PublishedAt).TotalDays;
            Assert.Equal((long)Math.Floor(scaled.Views * (1 - Math.Exp(-ageDays / scaled.GrowthTauDays))), scaled.ViewsAt(at));
        }
    }

    [Theory]
    [InlineData("tau")]
    [InlineData("vanish")]
    [InlineData("duration")]
    public void FromChannels_InvalidVideoTraits_Throws(string invalid)
    {
        var video = new SyntheticVideo("FIXTURE_v1", Anchor.AddDays(-1), 5);
        video = invalid switch
        {
            "tau" => video with { GrowthTauDays = 0 },
            "vanish" => video with { VanishedAt = video.PublishedAt },
            _ => video with { DurationSeconds = -1 },
        };
        var channel = new SyntheticChannel("FIXTURE_UC1", "FIXTURE_UU1", Anchor.AddDays(-30), 10, ["q"], null, [video]);

        Assert.Throws<ArgumentException>(() => SyntheticWorld.FromChannels([channel]));
    }

    private static List<SyntheticVideo> Videos(SyntheticWorld world) => world.Channels.SelectMany(c => c.Uploads).ToList();

    private static List<string> NewTraits(SyntheticWorld world) => Videos(world)
        .Select(v => string.Create(CultureInfo.InvariantCulture,
            $"{v.DurationSeconds}|{v.MadeForKids}|{v.CategoryId}|{v.GrowthTauDays:R}|{v.VanishedAt:O}|{v.Title}"))
        .ToList();

    private static string Traits(SyntheticChannel c) =>
        $"{c.ChannelId}|{c.UploadsPlaylistId}|{c.AccountCreatedAt:O}|{c.Subscribers}|{string.Join(",", c.Queries)}|" +
        $"{c.VanishedAt:O}|{string.Join(",", c.Uploads.Select(v => $"{v.VideoId}@{v.PublishedAt:O}"))}";

    private static void AssertSameChannel(SyntheticChannel expected, SyntheticChannel actual)
    {
        Assert.Equal(Traits(expected), Traits(actual));
        Assert.Equal(expected.Uploads.Select(v => v.Views), actual.Uploads.Select(v => v.Views));
    }
}
