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

    private static string Traits(SyntheticChannel c) =>
        $"{c.ChannelId}|{c.UploadsPlaylistId}|{c.AccountCreatedAt:O}|{c.Subscribers}|{string.Join(",", c.Queries)}|" +
        $"{c.VanishedAt:O}|{string.Join(",", c.Uploads.Select(v => $"{v.VideoId}@{v.PublishedAt:O}"))}";

    private static void AssertSameChannel(SyntheticChannel expected, SyntheticChannel actual)
    {
        Assert.Equal(Traits(expected), Traits(actual));
        Assert.Equal(expected.Uploads.Select(v => v.Views), actual.Uploads.Select(v => v.Views));
    }
}
