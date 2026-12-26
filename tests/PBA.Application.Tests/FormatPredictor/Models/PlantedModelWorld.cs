using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>
/// A planted world (slice 7 plan 8), after planning/format-predictor/prototypes/model_a_prototype.py: 40 formats,
/// effects on each channel's true plan, the overall rate held at 10%, and the model seeing only what the plan allows by
/// day 21: 0 to 3 early videos, story labels wrong 15% of the time. Effects are on the log-odds scale.
/// </summary>
internal sealed record WorldSpec(
    double FormatSd = 0.6, double Shorts = 0, double Pace = 0, double StorySd = 0,
    double SilenceLeak = 0, bool SilenceFlag = false, double VanishLeak = 0, double EarlyViews = 0, bool EarlyNoise = false);

internal static class PlantedModelWorld
{
    private const int Formats = 40;
    private const int StoryTypes = 7;
    private const long Level = 10000;

    public static readonly IReadOnlyList<Guid> FormatIds =
        [.. Enumerable.Range(1, Formats).Select(i => new Guid($"00000000-0000-0000-0000-{i:D12}"))];

    /// <summary>Generates, freezes on the first <paramref name="train"/> channels, predicts the rest and scores them.</summary>
    public static ShipRule.Decision Run(WorldSpec w, int seed, int n = 2000, int train = 600)
    {
        var channels = Generate(w, n, new Random(seed));
        var settings = new FrozenSettings(new OutcomeSettings(Level, 56, 6, 14, 2, [], 0.5, 0.5), [Level],
            ModelSettings(minChannels: train, minSuccesses: 20, minScored: 400), Rules, FeatureSet.Version);
        var training = channels.Take(train)
            .Select(c => new TrainingChannel(c.Id, c.A!.Features, c.B!.Features,
                new Dictionary<long, bool> { [Level] = c.Results[Level].Outcome == ChannelOutcome.Success }))
            .ToList();
        var row = FreezeRow(T0, FormatIds, 1000);
        var versions = Freezer.Fit(training, FormatIds, settings, null).Select(m => new LoadedVersion(new FormatModelVersion
        {
            Id = Guid.NewGuid(), FreezeId = row.Id, Kind = m.Kind, Level = m.Level, TrainingChannels = train, TrainingSuccesses = 0,
            FeatureSetVersion = FeatureSet.Version, Seed = 7, ModelJson = "{}", CreatedAt = T0, Source = DataSource.Fixture,
        }, m)).ToList();
        var freeze = new LoadedFreeze(row, settings, null, versions);
        var members = channels.Skip(train).ToList();
        var predictions = PredictionWriter.Due(freeze, members, new HashSet<(Guid, Guid)>(), T0)
            .ToDictionary(p => (p.VersionId, p.ChannelId), p => p.Probability);
        return FreezeScorer.Score(freeze, members, predictions).Decision;
    }

    private static List<ModelChannel> Generate(WorldSpec w, int n, Random rng)
    {
        var formatEffect = Enumerable.Range(0, Formats).Select(_ => Normal(rng) * w.FormatSd).ToArray();
        var storyEffect = Enumerable.Range(0, StoryTypes).Select(_ => Normal(rng) * w.StorySd).ToArray();
        var plans = Enumerable.Range(0, n).Select(_ => new Plan(rng.Next(Formats), rng.NextDouble(), Normal(rng), rng.Next(StoryTypes),
            Normal(rng))).ToList();
        var rest = plans.Select(p => formatEffect[p.Format] + w.Shorts * (p.Lean - 0.5) * 2 + w.Pace * p.Pace + storyEffect[p.Story]
            + w.EarlyViews * p.Quality).ToArray();
        var intercept = CentredIntercept(rest, 0.10);
        return [.. plans.Select((p, i) => Channel(w, p, rng.NextDouble() < Sigmoid(intercept + rest[i]), i, rng))];
    }

    private sealed record Plan(int Format, double Lean, double Pace, int Story, double Quality);

    private static ModelChannel Channel(WorldSpec w, Plan p, bool success, int index, Random rng)
    {
        var early = Math.Min(Poisson(rng, 1.8), 3);
        if (!success && rng.NextDouble() < w.SilenceLeak)
        {
            early = 0;
        }
        var videos = Enumerable.Range(0, early).Select(_ => Video(w, p, success, rng)).ToList();
        // The flagged world shows silence as a clean step the model can see: 0 uploads if silent, 3 otherwise.
        var uploads = w.SilenceFlag ? (early == 0 ? 0 : 3) : 1 + Poisson(rng, 3);
        SnapshotFeatures Features(IEnumerable<SnapshotVideo> vs) =>
            new(FormatIds[p.Format], uploads, Math.Exp(0.6 * p.Pace), rng.Next(90), [.. vs]);
        var a = Features(videos.Select(v => v with { Day7Level1 = null, Day7Level2 = null }));
        var b = Features(videos);
        var outcome = success ? ChannelOutcome.Success : ChannelOutcome.Failure;
        return new ModelChannel(Guid.NewGuid(), FormatIds[p.Format], T0.AddHours(index),
            new Dictionary<long, ChannelResult> { [Level] = Result(outcome) },
            new StoredSnapshot(Guid.NewGuid(), a), new StoredSnapshot(Guid.NewGuid(), b));
    }

    private static SnapshotVideo Video(WorldSpec w, Plan p, bool success, Random rng)
    {
        var shorts = rng.NextDouble() < p.Lean;
        var seen = rng.NextDouble() > 0.15 ? p.Story : rng.Next(StoryTypes);
        IReadOnlyList<SnapshotLabel> labels = !success && rng.NextDouble() < w.VanishLeak ? [] : [new((StoryType)seen, "v1")];
        bool? l1 = null, l2 = null;
        if (w.EarlyNoise)
        {
            (l1, l2) = (rng.NextDouble() < 0.2, rng.NextDouble() < 0.03);
        }
        else if (w.EarlyViews > 0)
        {
            (l1, l2) = (p.Quality + Normal(rng) * 0.5 > 0.8, p.Quality + Normal(rng) * 0.5 > 1.8);
        }
        return new SnapshotVideo(Guid.NewGuid(), shorts, labels, l1, l2, false);
    }

    private static double CentredIntercept(double[] rest, double rate)
    {
        var (lo, hi) = (-15.0, 5.0);
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = rest.Average(r => Sigmoid(mid + r)) < rate ? (mid, hi) : (lo, mid);
        }
        return (lo + hi) / 2;
    }

    private static double Sigmoid(double x) => 1 / (1 + Math.Exp(-x));

    private static double Normal(Random rng) =>
        Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());

    private static int Poisson(Random rng, double mean)
    {
        var (limit, k, product) = (Math.Exp(-mean), 0, rng.NextDouble());
        while (product > limit)
        {
            k++;
            product *= rng.NextDouble();
        }
        return k;
    }
}
