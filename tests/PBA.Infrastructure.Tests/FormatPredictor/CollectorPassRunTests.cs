using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using Codes = PBA.Application.Common.Interfaces.PublicChannelErrorCodes;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 6, section 4.2: a quota day is settled in at most three attempts, and a rerun runs only the steps the
// code table says rerun, so one outage costs one step's work, not the day, and a persistent fault can't loop.
public class CollectorPassRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero); // noon Pacific

    private readonly CollectorTestHost _h = new(Now);

    public CollectorPassRunTests() => _h.SeedRetentionRun(Now);

    [Theory]
    [InlineData(Codes.Transient, true)]
    [InlineData(Codes.RateLimited, true)]
    [InlineData(Codes.Misconfigured, true)]
    [InlineData(StepOutcome.Error, true)]
    [InlineData(Codes.QuotaExceeded, false)]
    [InlineData(Codes.QuotaRefused, false)]
    [InlineData(Codes.NotApproved, false)]
    [InlineData(StepOutcome.Finished, false)]
    [InlineData(LabellingRunResult.DailyCap, false)]
    [InlineData(LabellingRunResult.PromptDrift, false)]
    public async Task Rerun_RunsOnlyTheStepsWhoseEndingReruns(string ending, bool reruns)
    {
        var first = new ScriptedStep("First", StepOutcome.Finished);
        var second = new ScriptedStep("Second", ending, StepOutcome.Finished);
        await using var provider = _h.Build(first, second);

        await _h.Collector(provider).RunPassAsync(default);
        var again = await _h.Collector(provider).RunPassAsync(default);

        Assert.Equal(reruns ? CollectorPassOutcome.Ran : CollectorPassOutcome.AlreadyRanToday, again);
        Assert.Equal((1, reruns ? 2 : 1), (first.Runs, second.Runs));
        Assert.Equal(reruns ? 2 : 1, _h.All<CollectorPassRun>().Count);
    }

    [Fact]
    public async Task Rerun_AtMostThreeAttemptsADay()
    {
        var flaky = new ScriptedStep("Flaky", Codes.Transient);
        await using var provider = _h.Build(flaky);
        var outcomes = new List<CollectorPassOutcome>();

        for (var i = 0; i < 5; i++)
        {
            outcomes.Add(await _h.Collector(provider).RunPassAsync(default));
        }

        Assert.Equal(
            [CollectorPassOutcome.Ran, CollectorPassOutcome.Ran, CollectorPassOutcome.Ran,
             CollectorPassOutcome.AlreadyRanToday, CollectorPassOutcome.AlreadyRanToday],
            outcomes);
        Assert.Equal(3, flaky.Runs);
        Assert.Equal([1, 2, 3], _h.All<CollectorPassRun>().Select(p => p.Attempt).Order());
    }

    // A bad key stops the pass; the steps after it never ended, so the next attempt runs them and the stopped one.
    [Fact]
    public async Task Misconfigured_StopsLaterSteps_WhichRunInTheNextAttempt()
    {
        var first = new ScriptedStep("First", StepOutcome.Finished);
        var keyed = new ScriptedStep("Keyed", Codes.Misconfigured, StepOutcome.Finished);
        var later = new ScriptedStep("Later", StepOutcome.Finished);
        await using var provider = _h.Build(first, keyed, later);

        await _h.Collector(provider).RunPassAsync(default);
        Assert.Equal((1, 1, 0), (first.Runs, keyed.Runs, later.Runs));
        Assert.NotNull(Assert.Single(_h.All<CollectorPassRun>()).CompletedAt);

        await _h.Collector(provider).RunPassAsync(default);
        Assert.Equal((1, 2, 1), (first.Runs, keyed.Runs, later.Runs));
        Assert.Equal(CollectorPassOutcome.AlreadyRanToday, await _h.Collector(provider).RunPassAsync(default));
    }

    // A crash mid-pass leaves the pass open, with only the steps that ended. The next tick runs the rest.
    [Fact]
    public async Task CrashMidPass_TheUnfinishedStepsRunNext()
    {
        var pass = new CollectorPassRun { QuotaDay = QuotaDay.For(Now), Source = DataSource.Fixture, Attempt = 1, StartedAt = Now };
        _h.Seed(pass, new CollectorStepRun { CollectorPassRunId = pass.Id, Step = "First", Ending = StepOutcome.Finished, EndedAt = Now });
        var first = new ScriptedStep("First", StepOutcome.Finished);
        var second = new ScriptedStep("Second", StepOutcome.Finished);
        await using var provider = _h.Build(first, second);

        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));

        Assert.Equal((0, 1), (first.Runs, second.Runs));
        Assert.Equal(2, _h.All<CollectorPassRun>().Single(p => p.Attempt == 2).Attempt);
    }

    // The record is per source: a fixture pass never settles a live day.
    [Fact]
    public async Task DayState_IsPerSource()
    {
        var pass = new CollectorPassRun { QuotaDay = QuotaDay.For(Now), Source = DataSource.YouTubeApi, Attempt = 1, StartedAt = Now };
        _h.Seed(pass, new CollectorStepRun { CollectorPassRunId = pass.Id, Step = "First", Ending = StepOutcome.Finished, EndedAt = Now });
        var first = new ScriptedStep("First", StepOutcome.Finished);
        await using var provider = _h.Build(first);

        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));
        Assert.Equal(1, first.Runs);
    }

    [Fact]
    public async Task StepEnding_SavedWithItsCounts()
    {
        await using var provider = _h.Build(new ScriptedStep("First", Codes.QuotaRefused));

        await _h.Collector(provider).RunPassAsync(default);

        var step = Assert.Single(_h.All<CollectorStepRun>());
        Assert.Equal(("First", Codes.QuotaRefused, 1, 0), (step.Step, step.Ending, step.Due, step.Done));
    }

    [Theory]
    [InlineData(Codes.QuotaRefused, null, Codes.QuotaRefused, 1)]
    [InlineData(Codes.QuotaRefused, Codes.Transient, Codes.Transient, 1)]
    [InlineData(Codes.QuotaRefused, Codes.QuotaRefused, Codes.QuotaRefused, 2)]
    [InlineData(null, null, StepOutcome.Finished, 0)]
    public void FromStops_MoreSevereWins_RefusalsCounted(string? a, string? b, string ending, int refusals)
    {
        var outcome = StepOutcome.FromStops(a, b, 10, 4);

        Assert.Equal((ending, 10, 4, refusals), (outcome.Ending, outcome.Due, outcome.Done, outcome.Refusals));
    }

    [Fact]
    public void RunResults_MapToOutcomes()
    {
        var tracking = new TrackingRunResult(5, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, Codes.RateLimited)
        {
            ReadingsDue = 7, ReadingsAnswered = 6,
        };
        var labelling = new LabellingRunResult(3, 1, 0, 0, 0, LabellingRunResult.DailyCap) { Awaiting = 9 };
        var enrolment = new EnrolmentRunResult(1, 2, 0, 1, null) { Awaiting = 6 };
        var discovery = new DiscoveryRunResult(3, 0, Codes.QuotaRefused);

        Assert.Equal(new StepOutcome(Codes.RateLimited, 7, 6, 0), tracking.ToOutcome());
        Assert.Equal(new StepOutcome(LabellingRunResult.DailyCap, 9, 4, 0), labelling.ToOutcome());
        Assert.Equal(new StepOutcome(StepOutcome.Finished, 6, 4, 0), enrolment.ToOutcome());
        Assert.Equal(new StepOutcome(Codes.QuotaRefused, 3, 0, 1), discovery.ToOutcome());
        Assert.False(labelling.ToOutcome().Reruns);
    }
}
