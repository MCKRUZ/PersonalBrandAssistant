using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.LabellingStepHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Spend limits, failure counting and the no-titles-in-logs rule.
public class LabellingStepLimitTests
{
    private static Task<string> Throw(string message = "provider down") => Task.FromException<string>(new InvalidOperationException(message));

    [Fact]
    public async Task ThrowingCall_DoesNotStopOthers_AndIsCountedApartFromBadAnswers()
    {
        var h = new LabellingStepHarness();
        var bad = h.AddVideo("bad", Start.AddDays(-3));
        var down = h.AddVideo("down", Start.AddDays(-2));
        var ok = h.AddVideo("ok", Start.AddDays(-1));
        h.Sidecar.Handler = m => m.Contains(TitleOf("bad")) ? Task.FromResult("not json")
            : m.Contains(TitleOf("down")) ? Throw() : Task.FromResult(Reply());

        var result = await h.RunAsync();

        Assert.Equal((1, 1, 1), (result.Labelled, result.Rejected, result.CallFailures));
        Assert.Equal((1, 0, LabelAttempt.NotJson), (h.LabelOf(bad).Attempts, h.LabelOf(bad).CallFailures, h.LabelOf(bad).LastError));
        Assert.Equal((0, 1, LabelAttempt.Refused), (h.LabelOf(down).Attempts, h.LabelOf(down).CallFailures, h.LabelOf(down).LastError));
        Assert.NotNull(h.LabelOf(ok).LabelledAt);
    }

    [Fact]
    public async Task BadAnswers_ExhaustAtMaxAttempts()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        h.Sidecar.Handler = _ => Task.FromResult(Reply(story: "Documentary"));

        for (var i = 0; i < 5; i++)
        {
            await h.RunAsync();
        }

        Assert.Equal(3, h.CallsFor("a"));
        Assert.NotNull(h.LabelOf(a).ExhaustedAt);
        Assert.Null(h.LabelOf(a).LabelledAt);
    }

    // A title the model always refuses (an empty reply throws) must not be retried forever.
    [Fact]
    public async Task AlwaysThrowingVideo_ExhaustsAtMaxCallsPerVideo()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        h.Sidecar.Handler = _ => Throw();

        for (var i = 0; i < 8; i++)
        {
            await h.RunAsync();
        }

        Assert.Equal(6, h.CallsFor("a"));
        Assert.Equal((6, 6, 0), (h.LabelOf(a).Calls, h.LabelOf(a).CallFailures, h.LabelOf(a).Attempts));
        Assert.NotNull(h.LabelOf(a).ExhaustedAt);
    }

    // A crash (or a failed save) after a call is counted but before its answer is applied leaves Calls at the cap with
    // no ExhaustedAt. The cap must still hold: the video is marked exhausted, not called a seventh time.
    [Fact]
    public async Task CallsAtTheCapWithoutAnAnswer_AreExhaustedWithoutAnotherCall()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        h.AddVideo("b");
        h.Seed(new VideoLabel
        {
            CohortVideoId = a.Id, LabellerVersion = "v1", RequestedModel = "m", PromptHash = "h", Calls = 6,
            FirstAttemptAt = Start.AddDays(-1), Source = a.Source,
        });

        var result = await h.RunAsync();

        Assert.Equal((0, 1), (h.CallsFor("a"), h.CallsFor("b")));
        Assert.Equal(6, h.LabelOf(a).Calls);
        Assert.NotNull(h.LabelOf(a).ExhaustedAt);
        Assert.Equal(1, result.Exhausted);
        Assert.Null(result.StopCode);
    }

    // Lowering MaxAttempts in config must not buy a label that already meets the new limit one more call.
    [Fact]
    public async Task AttemptsAtTheLimitWithoutAnAnswer_AreExhaustedWithoutAnotherCall()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        h.Seed(new VideoLabel
        {
            CohortVideoId = a.Id, LabellerVersion = "v1", RequestedModel = "m", PromptHash = "h", Calls = 3, Attempts = 3,
            FirstAttemptAt = Start.AddDays(-1), Source = a.Source,
        });

        var result = await h.RunAsync();

        Assert.Equal(0, h.CallsFor("a"));
        Assert.Equal((3, 3), (h.LabelOf(a).Calls, h.LabelOf(a).Attempts));
        Assert.NotNull(h.LabelOf(a).ExhaustedAt);
        Assert.Equal(1, result.Exhausted);
    }

    // The pause between calls is for the model provider; a video that made no call gets none. The pause runs on real
    // time (TestClock makes no timers), so a 60-second pause would outlast the 10-second limit.
    [Fact]
    public async Task VideoThatMakesNoCall_IsNotFollowedByThePause()
    {
        var h = new LabellingStepHarness { Labelling = new() { Enabled = true, DelayMs = 60_000 } };
        var a = h.AddVideo("a");
        h.Seed(new VideoLabel
        {
            CohortVideoId = a.Id, LabellerVersion = "v1", RequestedModel = "m", PromptHash = "h", Calls = 6,
            FirstAttemptAt = Start.AddDays(-1), Source = a.Source,
        });

        var result = await h.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, result.Exhausted);
    }

    [Fact]
    public async Task VideosWithFailedCalls_GoAfterFreshOnes()
    {
        var h = new LabellingStepHarness();
        var older = h.AddVideo("older", Start.AddDays(-9));
        h.AddVideo("newer", Start.AddDays(-1));
        h.Seed(new VideoLabel
        {
            CohortVideoId = older.Id, LabellerVersion = "v1", RequestedModel = "m", PromptHash = "h", Calls = 1, CallFailures = 1,
            FirstAttemptAt = Start.AddDays(-1), Source = older.Source,
        });

        await h.RunAsync();

        Assert.Contains(TitleOf("newer"), h.Sidecar.UserMessages[0]);
        Assert.Contains(TitleOf("older"), h.Sidecar.UserMessages[1]);
    }

    [Fact]
    public async Task ThreeThrownCallsInARow_StopTheRun()
    {
        var h = new LabellingStepHarness();
        Enumerable.Range(0, 5).ToList().ForEach(i => h.AddVideo($"v{i}", Start.AddDays(-10 + i)));
        h.Sidecar.Handler = _ => Throw();

        var result = await h.RunAsync();

        Assert.Equal(LabellingRunResult.ConsecutiveFailures, result.StopCode);
        Assert.Equal(3, h.Sidecar.UserMessages.Count);
    }

    // A success in between resets the count: scattered bad titles are not an outage.
    [Fact]
    public async Task ThrownCallsNotInARow_DoNotStopTheRun()
    {
        var h = new LabellingStepHarness();
        var names = new[] { "f1", "f2", "ok1", "f3", "f4", "ok2", "f5" };
        for (var i = 0; i < names.Length; i++)
        {
            h.AddVideo(names[i], Start.AddDays(-20 + i));
        }

        h.Sidecar.Handler = m => m.Contains("Title of ok") ? Task.FromResult(Reply()) : Throw();

        var result = await h.RunAsync();

        Assert.Null(result.StopCode);
        Assert.Equal(7, h.Sidecar.UserMessages.Count);
    }

    // The call row is saved before the call, so spend survives a failed save of the result.
    [Fact]
    public async Task CallIsRecordedBeforeItIsMade_ResultSaveFailing_KeepsTheCall()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a", Start.AddDays(-2));
        var b = h.AddVideo("b", Start.AddDays(-1));
        var failResult = new FailingSave(ctx => ctx.ChangeTracker.Entries<VideoLabel>()
            .Any(e => e.Entity.CohortVideoId == a.Id && e.Entity.LabelledAt != null));

        var result = await h.RunAsync(failResult);

        Assert.Equal(1, result.SaveFailures);
        Assert.Equal((1, (DateTimeOffset?)null), (h.LabelOf(a).Calls, h.LabelOf(a).LabelledAt));
        Assert.NotNull(h.LabelOf(b).LabelledAt);
        Assert.Equal(2, h.CallRows());
    }

    [Fact]
    public async Task CallRecordSaveFailing_MakesNoCall()
    {
        var h = new LabellingStepHarness();
        h.AddVideo("a");
        var failRecord = new FailingSave(ctx => ctx.ChangeTracker.Entries<LabellingCall>().Any());

        var result = await h.RunAsync(failRecord);

        Assert.Equal(1, result.SaveFailures);
        Assert.Empty(h.Sidecar.UserMessages);
        Assert.Empty(h.Labels());
    }

    // Counted from the call rows, so a second step instance (a restart) can't spend past the cap.
    [Fact]
    public async Task DailyCap_IsCountedFromCallRows_AcrossRuns_AndResetsNextQuotaDay()
    {
        var h = new LabellingStepHarness { Labelling = new() { Enabled = true, DelayMs = 0, MaxCallsPerDay = 3 } };
        Enumerable.Range(0, 5).ToList().ForEach(i => h.AddVideo($"v{i}", Start.AddDays(-10 + i)));

        var first = await h.RunAsync();
        var restarted = await h.RunAsync();
        h.Clock.Advance(TimeSpan.FromDays(1));
        var nextDay = await h.RunAsync();

        Assert.Equal((LabellingRunResult.DailyCap, 3), (first.StopCode, first.Labelled));
        Assert.Equal((LabellingRunResult.DailyCap, 0), (restarted.StopCode, restarted.Labelled));
        Assert.Equal((null, 2), (nextDay.StopCode, nextDay.Labelled));
        Assert.Equal(5, h.Sidecar.UserMessages.Count);
    }

    [Fact]
    public async Task RunStops_AtMaxRunMinutes()
    {
        var h = new LabellingStepHarness { Labelling = new() { Enabled = true, DelayMs = 0, MaxRunMinutes = 90 } };
        Enumerable.Range(0, 5).ToList().ForEach(i => h.AddVideo($"v{i}", Start.AddDays(-10 + i)));
        h.Sidecar.Handler = _ =>
        {
            h.Clock.Advance(TimeSpan.FromMinutes(50));
            return Task.FromResult(Reply());
        };

        var result = await h.RunAsync();

        Assert.Equal(LabellingRunResult.MaxRunMinutes, result.StopCode);
        Assert.Equal(2, h.Sidecar.UserMessages.Count);
    }

    // Titles are YouTube data under the 30-day rule; logs outlive it. Model text is untrusted and may echo the title.
    [Fact]
    public async Task Logs_HoldNoTitleAndNoModelText()
    {
        var h = new LabellingStepHarness();
        h.AddVideo("secret-a", Start.AddDays(-3));
        h.AddVideo("secret-b", Start.AddDays(-2));
        h.AddVideo("secret-c", Start.AddDays(-1));
        h.Sidecar.Handler = m => m.Contains(TitleOf("secret-a")) ? Task.FromResult("MODEL-TEXT " + TitleOf("secret-a"))
            : m.Contains(TitleOf("secret-b")) ? Throw("flagged_input: " + TitleOf("secret-b")) : Task.FromResult(Reply());
        var failSave = new FailingSave(ctx => ctx.ChangeTracker.Entries<VideoLabel>().Any(e => e.Entity.LabelledAt != null));

        await h.RunAsync(failSave);

        Assert.NotEmpty(h.Logger.Entries);
        Assert.All(h.Logger.Entries, e =>
        {
            Assert.DoesNotContain("Title of", e.Message);
            Assert.DoesNotContain("MODEL-TEXT", e.Message);
            Assert.True(e.Exception is null || !e.Exception.ToString().Contains("Title of"), e.Message);
        });
    }
}
