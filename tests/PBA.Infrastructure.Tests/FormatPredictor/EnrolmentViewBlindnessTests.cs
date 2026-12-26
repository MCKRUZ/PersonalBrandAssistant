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
// produce the same sample, the same decisions and the same calls in the same order.
public class EnrolmentViewBlindnessTests(ITestOutputHelper output)
{
    private const int WorldSeed = 20260715;
    private const int ViewSeed = 977;
    private const int Passes = 4;
    private const int StratumTarget = 8;
    private static readonly string[] Queries = ["alpha", "beta", "gamma"];

    [Fact]
    public async Task Enrolment_TwoWorldsDifferingOnlyInViews_ProduceIdenticalDecisions()
    {
        output.WriteLine($"world seed {WorldSeed}, view seed {ViewSeed}");
        // Ranges narrowed so that, within four weekly passes, some slow channels age out of a 30-day window.
        var worldA = SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = WorldSeed, Anchor = Start, Queries = Queries,
            AccountAgeDays = (10, 60), MaxFirstUploadDelayDays = 20, UploadCount = (0, 4),
        });
        var worldB = worldA.WithScaledViews(ViewSeed, zeroFraction: 0.2);
        Assert.NotEqual(TotalViews(worldA), TotalViews(worldB));

        var a = await RunWorldAsync(worldA);
        var b = await RunWorldAsync(worldB);

        foreach (var label in a.Labels.GroupBy(l => l).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{label.Key}: {label.Count()}");
        }

        AssertNotVacuous(a);
        Assert.Equal(a.Outcomes, b.Outcomes);
        Assert.Equal(a.DecisionSequences, b.DecisionSequences);
        Assert.Equal(a.EnrolmentDetails, b.EnrolmentDetails);
        Assert.Equal(a.CallLog, b.CallLog);
    }

    private static async Task<WorldRun> RunWorldAsync(SyntheticWorld world)
    {
        var h = new EnrolmentTestHarness();
        h.Configure(new FormatPredictorEnrolmentOptions { StratumTarget = StratumTarget, MaxAgeDays = 30 });
        h.Seed([.. world.Channels.Select((c, i) => Candidate(c.ChannelId, StratumFor(i), Start.AddHours(-(i % 13))))]);
        var recording = new RecordingPublicChannelDataSource(h.Fixture(world));

        for (var pass = 0; pass < Passes; pass++)
        {
            await h.RunAsync(recording);
            h.Clock.Advance(TimeSpan.FromDays(h.Options.CurrentValue.Enrolment.DeferredRecheckDays));
        }

        return WorldRun.From(h, recording);
    }

    private static void AssertNotVacuous(WorldRun run)
    {
        Assert.All(new[] { CohortStatus.Enrolled, CohortStatus.Rejected, CohortStatus.Vanished }, status =>
            Assert.Contains(run.Outcomes, o => o.Value == status));
        Assert.Contains(run.DecisionSequences, d => d.Value.Any(x => x.Outcome == EnrolmentOutcome.Deferred));
        Assert.All(
            new[] { EnrolmentRejectionLabel.StratumFull, EnrolmentRejectionLabel.AgeUndeterminable, EnrolmentRejectionLabel.NeverReachedMinimumUploads },
            label => Assert.Contains(label, run.Labels));
    }

    // Strata are deliberately uneven: a small one that never fills, so its deferred channels are re-checked
    // until they age out (NeverReachedMinimumUploads), and two large ones that fill (StratumFull). A full
    // stratum rejects re-checks on capacity first, so with even strata the age-out case never shows.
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
