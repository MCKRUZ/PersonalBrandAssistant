using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using Xunit.Abstractions;
using static PBA.Infrastructure.Tests.FormatPredictor.EnrolmentTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The slice 2 headline guarantee. The owner's earlier analysis failed because it looked at winners first,
// so who joins the sample must not depend on views at all. Two worlds that differ only in view counts must
// produce the same sample, the same decisions and the same calls in the same order. Since owner decision
// Q23 each channel is decided once, at first sight, so the runs are one pass per batch of new candidates.
public class EnrolmentViewBlindnessTests(ITestOutputHelper output)
{
    private const int WorldSeed = 20260715;
    private const int ViewSeed = 977;
    private const int Batches = 4;
    private const int StratumTarget = 8;
    private static readonly string[] Queries = ["alpha", "beta", "gamma"];
    private static readonly Guid TwinStratum = new(9, 0, 0, new byte[8]);

    [Fact]
    public async Task Enrolment_TwoWorldsDifferingOnlyInViews_ProduceIdenticalDecisions()
    {
        output.WriteLine($"world seed {WorldSeed}, view seed {ViewSeed}");
        // Narrow ranges so that some channels are already past a 30-day window when first seen.
        var generated = SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = WorldSeed, Anchor = Start, Queries = Queries,
            AccountAgeDays = (10, 60), MaxFirstUploadDelayDays = 20, UploadCount = (0, 4),
        });
        var worldA = WithTwins(generated, firstTwinViews: 0, secondTwinViews: 1_000_000);
        var worldB = WithTwins(generated.WithScaledViews(ViewSeed, zeroFraction: 0.2), firstTwinViews: 1_000_000, secondTwinViews: 0);
        Assert.NotEqual(TotalViews(worldA), TotalViews(worldB));

        var a = await RunWorldAsync(worldA, generated.Channels.Count);
        var b = await RunWorldAsync(worldB, generated.Channels.Count);

        foreach (var label in a.Labels.GroupBy(l => l).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{label.Key}: {label.Count()}");
        }

        AssertNotVacuous(a);
        // The twins sit on the twin stratum's last slot: the one found first takes it in both worlds, though
        // their views are swapped, so a views-driven order would hand the slot to the other twin.
        Assert.All(new[] { a, b }, run =>
        {
            Assert.Equal(CohortStatus.Enrolled, run.Outcomes["FIXTURE_UCtwin1"]);
            Assert.Equal(CohortStatus.Rejected, run.Outcomes["FIXTURE_UCtwin2"]);
        });
        Assert.Equal(a.Outcomes, b.Outcomes);
        Assert.Equal(a.DecisionSequences, b.DecisionSequences);
        Assert.Equal(a.EnrolmentDetails, b.EnrolmentDetails);
        Assert.Equal(a.CallLog, b.CallLog);
    }

    // The generated channels arrive in Batches batches, one day apart, and each batch gets one pass. The
    // twin stratum's 7 fillers and 2 twins arrive with the first batch, twin1 found an hour before twin2.
    private static async Task<WorldRun> RunWorldAsync(SyntheticWorld world, int generatedCount)
    {
        var h = new EnrolmentTestHarness();
        h.Configure(new FormatPredictorEnrolmentOptions { StratumTarget = StratumTarget, MaxAgeDays = 30 });
        var recording = new RecordingPublicChannelDataSource(h.Fixture(world));
        for (var batch = 0; batch < Batches; batch++)
        {
            var now = h.Clock.GetUtcNow();
            h.Seed([.. world.Channels.Select((c, i) => (c, i))
                .Where(x => x.i < generatedCount && x.i % Batches == batch)
                .Select(x => Candidate(x.c.ChannelId, StratumFor(x.i), now.AddHours(-(x.i % 13))))]);
            if (batch == 0)
            {
                h.Seed([.. world.Channels.Skip(generatedCount).Select((c, i) =>
                    Candidate(c.ChannelId, TwinStratum, now.AddHours(-20 + i)))]);
            }

            await h.RunAsync(recording);
            h.Clock.Advance(TimeSpan.FromDays(1));
        }

        return WorldRun.From(h, recording);
    }

    private static SyntheticWorld WithTwins(SyntheticWorld world, long firstTwinViews, long secondTwinViews) =>
        SyntheticWorld.FromChannels(
        [
            .. world.Channels,
            .. Enumerable.Range(0, StratumTarget - 1).Select(i => Channel($"filler{i}", uploads: 2, firstUploadDaysAgo: 10)),
            WithViews(Channel("twin1", uploads: 2, firstUploadDaysAgo: 10), firstTwinViews),
            WithViews(Channel("twin2", uploads: 2, firstUploadDaysAgo: 10), secondTwinViews),
        ], world.Seed);

    private static SyntheticChannel WithViews(SyntheticChannel channel, long views) =>
        channel with { Uploads = [.. channel.Uploads.Select(v => v with { Views = views })] };

    private static void AssertNotVacuous(WorldRun run)
    {
        Assert.All(new[] { CohortStatus.Enrolled, CohortStatus.Rejected, CohortStatus.Vanished }, status =>
            Assert.Contains(run.Outcomes, o => o.Value == status));
        Assert.All(
            new[] { EnrolmentRejectionLabel.StratumFull, EnrolmentRejectionLabel.TooOld, EnrolmentRejectionLabel.AgeUndeterminable },
            label => Assert.Contains(label, run.Labels));
        Assert.All(run.DecisionSequences, d => Assert.Single(d.Value));
    }

    // Uneven strata: a small one that never fills and two large ones that do (StratumFull).
    private static Guid StratumFor(int index) =>
        new(index % 10 == 0 ? 1 : 2 + index % 2, 0, 0, new byte[8]);

    private static long TotalViews(SyntheticWorld world) =>
        world.Channels.SelectMany(c => c.Uploads).Sum(v => v.Views);

    private sealed record WorldRun(
        SortedDictionary<string, CohortStatus> Outcomes,
        SortedDictionary<string, List<(EnrolmentOutcome Outcome, string Reasons)>> DecisionSequences,
        SortedDictionary<string, (int? AgeAtEnrolmentDays, bool ReusedAccount)> EnrolmentDetails,
        IReadOnlyList<string> CallLog,
        IReadOnlyList<string> Labels)
    {
        public static WorldRun From(EnrolmentTestHarness h, RecordingPublicChannelDataSource recording)
        {
            var channels = h.All<CohortChannel>();
            var idToChannel = channels.ToDictionary(c => c.Id, c => c.ChannelId);
            var decisions = h.All<EnrolmentDecision>().OrderBy(d => d.DecidedAt).ToList();
            var sequences = new SortedDictionary<string, List<(EnrolmentOutcome, string)>>(StringComparer.Ordinal);
            foreach (var group in decisions.GroupBy(d => idToChannel[d.CohortChannelId]))
            {
                sequences[group.Key] = [.. group.Select(d => (d.Outcome, string.Join(",", d.Reasons.Select(r => $"{r.Rule}:{r.Result}"))))];
            }

            return new WorldRun(
                new(channels.ToDictionary(c => c.ChannelId, c => c.Status), StringComparer.Ordinal),
                sequences,
                new(channels.ToDictionary(c => c.ChannelId, c => (c.AgeAtEnrolmentDays, c.ReusedAccount)), StringComparer.Ordinal),
                recording.Log,
                [.. decisions.Select(d => EnrolmentRejectionLabel.Of(d.Outcome, d.Reasons)).OfType<string>()]);
        }
    }
}
