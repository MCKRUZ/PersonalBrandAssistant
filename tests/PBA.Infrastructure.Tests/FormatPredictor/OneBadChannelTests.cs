using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Domain.Enums;
using Xunit;
using E = PBA.Infrastructure.Tests.FormatPredictor.EnrolmentTestHarness;
using T = PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The live client fails a whole channels.list call when Google returns one channel without a field its record needs.
// Every step that asks about channels in batches must isolate that channel, as the video methods do, so it fails
// alone: otherwise the same 49 neighbours go unanswered every day (the sweep, tracking) or are charged a failed
// attempt each (enrolment), and after five days are dropped from the cohort for nothing they did.
public class OneBadChannelTests
{
    private const string Bad = "FIXTURE_UCb";

    // Any channels.list call that includes the bad channel fails, as the live client's mapping does.
    private static ScriptedPublicChannelDataSource WithBadChannel(IPublicChannelDataSource inner, bool uploadsNotFound = false) => new()
    {
        OnGetChannels = ids => ids.Contains(Bad, StringComparer.Ordinal)
            ? Task.FromResult(PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(
                PublicChannelErrorCodes.Upstream, "YouTube returned item 'FIXTURE_UCb' without a field the record needs"))
            : inner.GetChannelsAsync(ids, default),
        OnGetUploads = (playlist, token) => uploadsNotFound
            ? Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(PublicChannelErrorCodes.NotFound))
            : inner.GetUploadsPageAsync(playlist, token, default),
        OnGetVideoStats = ids => inner.GetVideoStatsAsync(ids, default),
        OnGetVideoDetails = ids => inner.GetVideoDetailsAsync(ids, default),
    };

    [Fact]
    public async Task Enrolment_OneBadChannel_OnlyItIsChargedAnAttempt()
    {
        var h = new E();
        var world = SyntheticWorld.FromChannels([E.Channel("a"), E.Channel("b"), E.Channel("c")]);
        h.SeedCandidates(world);

        await h.RunAsync(WithBadChannel(h.Fixture(world)));

        Assert.Equal((CohortStatus.Candidate, 1), (h.Row(Bad).Status, h.Row(Bad).EvaluationCount));
        Assert.All(new[] { "FIXTURE_UCa", "FIXTURE_UCc" }, id => Assert.NotEqual(CohortStatus.Candidate, h.Row(id).Status));
    }

    [Fact]
    public async Task Sweep_OneBadChannel_TheOthersAreStillConfirmed()
    {
        var rows = new ExistenceSweepTestRows();
        var world = T.World(T.Channel("a"), T.Channel("b"), T.Channel("c"));
        foreach (var id in new[] { "a", "b", "c" })
        {
            rows.Enrolled(world, id, ExistenceSweepTestRows.Stale, ExistenceSweepTestRows.Stale);
        }

        await rows.SweepAsync(WithBadChannel(rows.H.Fixture(world)));

        Assert.Equal(ExistenceSweepTestRows.Stale, rows.H.ChannelRow(Bad).LastConfirmedAt);
        Assert.All(new[] { "FIXTURE_UCa", "FIXTURE_UCc" }, id => Assert.Equal(T.Start, rows.H.ChannelRow(id).LastConfirmedAt));
    }

    // A channel whose uploads list isn't found is checked directly the same run; the check that answers counts.
    [Fact]
    public async Task Tracking_OneBadChannel_TheOthersAreStillChecked()
    {
        var h = new T();
        var world = T.World(T.Channel("a"), T.Channel("b"), T.Channel("c"));
        foreach (var id in new[] { "FIXTURE_UCa", "FIXTURE_UCb", "FIXTURE_UCc" })
        {
            h.EnrolledChannel(world, id, T.Start.AddDays(-10));
        }

        await h.RunAsync(WithBadChannel(h.Fixture(world), uploadsNotFound: true));

        Assert.Equal(0, h.Tracking(Bad)!.UploadsChecksSucceeded);
        Assert.All(new[] { "FIXTURE_UCa", "FIXTURE_UCc" }, id => Assert.Equal(1, h.Tracking(id)!.UploadsChecksSucceeded));
    }
}
