using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Common;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Gap 9 over several days: a live channel that posts nothing must count one successful uploads check every day
// it is present, whatever left a pending marker behind (a failed channel check, an omission, or the sweep).
// Otherwise slice 5 would see a quiet channel as one that was never watched.
public class TrackingStepCoverageTests
{
    private const string ChannelId = "FIXTURE_UCA";
    private readonly TrackingTestHarness _h = new();

    private static Result<IReadOnlyList<ChannelFacts>> Present() =>
        Result<IReadOnlyList<ChannelFacts>>.Success([new ChannelFacts(ChannelId, Start.AddDays(-400), 100, 0, "FIXTURE_UUA")]);

    private static Result<IReadOnlyList<ChannelFacts>> Omitted() => Result<IReadOnlyList<ChannelFacts>>.Success([]);

    private static Result<IReadOnlyList<ChannelFacts>> Failed() =>
        PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.Upstream);

    // Every uploads check is not found (the channel posted nothing); channel checks answer in the given order.
    private ScriptedPublicChannelDataSource QuietChannel(params Result<IReadOnlyList<ChannelFacts>>[] channelAnswers)
    {
        _h.EnrolledChannel(World(Channel("A")), ChannelId, Start.AddDays(-10));
        var answers = ScriptedPublicChannelDataSource.Sequence(channelAnswers);
        return new ScriptedPublicChannelDataSource
        {
            OnGetUploads = (_, _) => Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(PublicChannelErrorCodes.NotFound)),
            OnGetChannels = _ => answers(),
        };
    }

    [Fact]
    public async Task Coverage_PostUploadsChannelCheckFailsOnce_LaterPresentDaysStillCount()
    {
        // Two failures: channel checks go through the splitter, which retries a failed call once the same run.
        var source = QuietChannel(Failed(), Failed(), Present());

        var results = await _h.PassDaily(() => source, 4);

        Assert.Equal([0, 1, 1, 1], results.Select(r => r.UploadsChecksSucceeded));
        var tracking = _h.Tracking(ChannelId)!;
        Assert.Equal(3, tracking.UploadsChecksSucceeded);
        Assert.Equal(0, tracking.UploadsChecksFailed);
        Assert.Equal(Start.AddDays(3), tracking.LastSuccessfulCheckAt);
        Assert.Null(tracking.AbsentSince);
    }

    [Fact]
    public async Task Coverage_NotFoundTwoDays_ChannelOmittedDayOne_ReturnsDayTwo_CountsDayTwoOnce()
    {
        var source = QuietChannel(Omitted(), Present());

        var results = await _h.PassDaily(() => source, 2);

        Assert.Equal([0, 1], results.Select(r => r.UploadsChecksSucceeded));
        var tracking = _h.Tracking(ChannelId)!;
        Assert.Equal(1, tracking.UploadsChecksSucceeded);
        Assert.Equal(Start.AddDays(1), tracking.LastSuccessfulCheckAt);
        Assert.Equal(0, tracking.ConsecutiveMisses);
        Assert.Null(tracking.AbsentSince);
        Assert.Equal(QuotaDay.For(Start.AddDays(1)), tracking.LastChannelCheckOn);
    }

    [Fact]
    public async Task Coverage_SweepOmissionLeavesMarker_LaterPresentDaysStillCount()
    {
        var source = QuietChannel(Present());
        var cohortChannelId = _h.ChannelRow(ChannelId).Id;
        await using (var db = _h.Factory.CreateDbContext())
        {
            // What the existence sweep does with an omitted channel after tracking has run for the day.
            await new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance)
                .ApplyAsync(cohortChannelId, ChannelObservation.Omitted, _h.T, Start.AddHours(-12), default);
        }

        var results = await _h.PassDaily(() => source, 3);

        Assert.Equal([1, 1, 1], results.Select(r => r.UploadsChecksSucceeded));
        Assert.Equal(3, _h.Tracking(ChannelId)!.UploadsChecksSucceeded);
        Assert.Equal(Start.AddDays(2), _h.Tracking(ChannelId)!.LastSuccessfulCheckAt);
    }
}
