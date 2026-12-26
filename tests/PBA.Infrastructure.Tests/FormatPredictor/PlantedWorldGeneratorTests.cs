using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The planted world's promises, checked on the generator alone: what a planted success or failure looks like is
// what makes the planted rate exactly the rate the results page should recover.
public class PlantedWorldGeneratorTests
{
    private const long Level = 10_000;
    private static readonly DateTimeOffset Anchor = new(2026, 11, 20, 20, 0, 0, TimeSpan.Zero);

    private static SyntheticWorldSpec Spec(int seed = 7) => new()
    {
        Seed = seed, Anchor = Anchor, Queries = ["a", "b", "c"], ChannelCount = 900, ExtraQueryProbability = 0,
        Planted = new PlantedOutcomeSpec { SuccessRates = [0.5, 0.2, 0.05], Level = Level, WindowSpanDays = 25 },
    };

    [Fact]
    public void Generate_Planted_SameSeedSameWorld_AndOneTruthPerChannel()
    {
        var first = SyntheticWorld.Generate(Spec());
        var second = SyntheticWorld.Generate(Spec());

        Assert.Equal(first.Planted, second.Planted, new TruthComparer());
        Assert.Equal(first.Channels.Select(c => c.ChannelId), first.Planted.Select(p => p.ChannelId));
        Assert.NotEqual(first.Planted.Select(p => p.Success), SyntheticWorld.Generate(Spec(8)).Planted.Select(p => p.Success));
    }

    [Fact]
    public void Generate_Planted_DiscoveryBeforeAnchor_WindowVideosAfterIt()
    {
        var world = SyntheticWorld.Generate(Spec());

        foreach (var (channel, truth) in world.Channels.Zip(world.Planted))
        {
            var discovery = channel.Uploads[0];
            Assert.InRange(discovery.PublishedAt, Anchor.AddDays(-6), Anchor.AddDays(-0.5));
            Assert.True(channel.AccountCreatedAt < discovery.PublishedAt);
            Assert.Equal(channel.Uploads.Skip(1).Select(v => v.VideoId), truth.WindowVideoIds);
            Assert.All(channel.Uploads.Skip(1), v => Assert.InRange(v.PublishedAt, Anchor.AddDays(1), Anchor.AddDays(25)));
            Assert.Equal([truth.Query], channel.Queries);
        }
    }

    [Fact]
    public void Generate_Planted_SuccessesClearTheLevel_FailuresNeverReachIt()
    {
        var world = SyntheticWorld.Generate(Spec());

        foreach (var (channel, truth) in world.Channels.Zip(world.Planted).Where(p => !p.Second.Missing))
        {
            var window = channel.Uploads.Skip(1).ToList();
            if (truth.Success)
            {
                Assert.InRange(window.Count, 2, 6);
                Assert.Null(channel.VanishedAt);
                Assert.False(truth.Quitter || truth.Vanishes);
                // By day 14 even the slowest growth (tau 6) leaves 90% of the final count.
                Assert.All(window, v => Assert.True(v.ViewsAt(v.PublishedAt.AddDays(14)) >= Level));
            }
            else
            {
                Assert.All(window, v => Assert.True(v.Views < Level));
                Assert.Equal(truth.Vanishes, channel.VanishedAt is not null);
                Assert.InRange(window.Count, truth.Quitter ? 0 : 2, truth.Quitter ? 1 : 6);
            }
        }
    }

    [Fact]
    public void Generate_Planted_VanishNeverFallsNearADayFourteenReading()
    {
        var world = SyntheticWorld.Generate(Spec() with { ChannelCount = 3000 });
        var vanishing = world.Channels.Where(c => c.VanishedAt is not null).ToList();

        Assert.NotEmpty(vanishing);
        Assert.All(vanishing, c => Assert.All(c.Uploads.Skip(1).Where(v => v.PublishedAt < c.VanishedAt), v =>
            Assert.False(c.VanishedAt >= v.PublishedAt.AddDays(13) && c.VanishedAt <= v.PublishedAt.AddDays(17),
                $"{c.ChannelId} vanishes {(c.VanishedAt!.Value - v.PublishedAt).TotalDays:F2} days after {v.VideoId}")));
    }

    [Fact]
    public void Generate_Planted_RatesAndShares_MatchTheSpec()
    {
        var world = SyntheticWorld.Generate(Spec() with { ChannelCount = 6000 });
        var kept = world.Planted.Where(p => !p.Missing).ToList();

        Assert.InRange(world.Planted.Count(p => p.Missing) / 6000.0, 0.08, 0.12);
        foreach (var (query, rate) in new[] { ("a", 0.5), ("b", 0.2), ("c", 0.05) })
        {
            var stratum = kept.Where(p => p.Query == query).ToList();
            Assert.InRange(stratum.Count(p => p.Success) / (double)stratum.Count, rate - 0.04, rate + 0.04);
        }

        var failures = kept.Where(p => !p.Success).ToList();
        Assert.InRange(failures.Count(p => p.Quitter) / (double)failures.Count, 0.12, 0.18);
        Assert.All(world.Planted.Where(p => p.Missing), p => Assert.InRange(p.WindowVideoIds.Count, 2, 6));
        Assert.Equal(world.Planted.Where(p => p.Missing).Sum(p => p.WindowVideoIds.Count), world.PlantedMissingVideoIds().Count);
    }

    [Theory]
    [InlineData(0.2, 3)]
    [InlineData(0.0, 2)]
    public void Generate_Planted_NeedsOneRatePerQueryAndNoExtraQueries(double extra, int rates)
    {
        var spec = Spec() with
        {
            ExtraQueryProbability = extra,
            Planted = Spec().Planted! with { SuccessRates = [.. Enumerable.Repeat(0.1, rates)] },
        };

        Assert.Throws<ArgumentException>(() => SyntheticWorld.Generate(spec));
    }

    private sealed class TruthComparer : IEqualityComparer<PlantedChannel>
    {
        public bool Equals(PlantedChannel? x, PlantedChannel? y) =>
            x is not null && y is not null && x with { WindowVideoIds = [] } == y with { WindowVideoIds = [] }
            && x.WindowVideoIds.SequenceEqual(y.WindowVideoIds);

        public int GetHashCode(PlantedChannel obj) => obj.ChannelId.GetHashCode(StringComparison.Ordinal);
    }
}
