using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.EnrolmentTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The evaluator turns found channels into the sample. A failing channel must not stall the run or leave
// partial rows, refusals must not be charged to channels, and channels are always taken in found order.
public class EnrolmentEvaluatorTests
{
    private readonly EnrolmentTestHarness _h = new();

    private static ChannelFacts Facts(string channelId, long videoCount = 5) =>
        new(channelId, Start.AddDays(-60), 100, videoCount, channelId.Replace("UC", "UU", StringComparison.Ordinal));

    [Fact]
    public async Task Evaluator_ProcessesInFirstFoundOrder_BatchesOf50()
    {
        var random = new Random(7);
        var candidates = Enumerable.Range(0, 120)
            .Select(i => Candidate($"FIXTURE_UC{i:D3}", firstFoundAt: Start.AddHours(-(i % 7))))
            .OrderBy(_ => random.Next()).ToList();
        _h.Seed([.. candidates]);
        var recording = new RecordingPublicChannelDataSource(new ScriptedPublicChannelDataSource());

        await _h.RunAsync(recording);

        var expected = candidates.OrderBy(c => c.FirstFoundAt).ThenBy(c => c.ChannelId, StringComparer.Ordinal)
            .Select(c => c.ChannelId).ToList();
        Assert.Equal([50, 50, 20], recording.ChannelBatches.Select(b => b.Count));
        Assert.Equal(expected, recording.ChannelBatches.SelectMany(b => b));
    }

    [Fact]
    public async Task Evaluator_ThrowAfterMetadataStaged_NoRowsForThatChannel_LedgerRowsKept_OthersDecided()
    {
        var world = SyntheticWorld.FromChannels([Channel("a"), Channel("b"), Channel("c")]);
        _h.SeedCandidates(world);
        var middle = _h.Row("FIXTURE_UCb").Id;
        var context = _h.Factory.CreateDbContext(o => o.AddInterceptors(new ThrowWhenMetadataFor(middle)));

        await _h.RunAsync(_h.Metered(_h.Fixture(world)), context);

        var failed = _h.Row("FIXTURE_UCb");
        Assert.Equal((CohortStatus.Candidate, 1), (failed.Status, failed.EvaluationCount));
        Assert.DoesNotContain(_h.All<CohortChannelMetadata>(), m => m.CohortChannelId == middle);
        Assert.DoesNotContain(_h.All<CohortChannelSnapshot>(), s => s.CohortChannelId == middle);
        Assert.Empty(_h.Decisions("FIXTURE_UCb"));
        Assert.All(new[] { "FIXTURE_UCa", "FIXTURE_UCc" }, id =>
        {
            Assert.Equal(CohortStatus.Enrolled, _h.Row(id).Status);
            Assert.Single(_h.Decisions(id));
        });
        Assert.Equal(2, _h.All<CohortChannelMetadata>().Count);
        var ledger = _h.All<QuotaLedgerEntry>();
        Assert.Equal(4, ledger.Count); // one channels.list and three uploads pages, the middle channel's included
        Assert.DoesNotContain(ledger, e => e.Outcome == QuotaCallOutcome.Reserved);
    }

    [Fact]
    public async Task Evaluator_SameChannelFailsRepeatedly_RejectedAsEvaluationErrorAtMaxAttempts()
    {
        _h.Configure(new FormatPredictorEnrolmentOptions { MaxEvaluationAttempts = 3 });
        var world = SyntheticWorld.FromChannels([Channel("a"), Channel("b"), Channel("c")]);
        _h.SeedCandidates(world);
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world))
        {
            BeforeCall = (method, arg) =>
            {
                if (method == "uploads" && arg.StartsWith("FIXTURE_UUb", StringComparison.Ordinal))
                {
                    throw new HttpRequestException("upstream reset");
                }
            },
        };

        for (var pass = 1; pass <= 2; pass++)
        {
            await _h.RunAsync(recording);
            Assert.Equal((CohortStatus.Candidate, pass), (_h.Row("FIXTURE_UCb").Status, _h.Row("FIXTURE_UCb").EvaluationCount));
        }

        await _h.RunAsync(recording);
        var rejected = _h.Row("FIXTURE_UCb");
        Assert.Equal(CohortStatus.Rejected, rejected.Status);
        var decision = Assert.Single(_h.Decisions("FIXTURE_UCb"));
        Assert.Equal(EnrolmentRules.AllNotEvaluated(), decision.Reasons);
        Assert.Equal(EnrolmentRejectionLabel.EvaluationError, EnrolmentRejectionLabel.Of(decision.Outcome, decision.Reasons));

        var callsBefore = recording.UploadPlaylists.Count;
        await _h.RunAsync(recording);
        Assert.Equal(callsBefore, recording.UploadPlaylists.Count);
        Assert.Equal(3, _h.Row("FIXTURE_UCb").EvaluationCount);
    }

    // Q23: a channel is decided once, at first sight. One with 2 uploads takes its slot, and later runs never
    // look at it again, so no re-check can see how its videos are doing.
    [Fact]
    public async Task Evaluator_FewUploads_EnrolledOnce_NeverEvaluatedAgain()
    {
        var world = SyntheticWorld.FromChannels([Channel("a", uploads: 2, firstUploadDaysAgo: 10)]);
        _h.SeedCandidates(world);

        for (var pass = 0; pass < 3; pass++)
        {
            await _h.RunAsync(_h.Fixture(world));
            _h.Clock.Advance(TimeSpan.FromDays(7));
        }

        var row = _h.Row("FIXTURE_UCa");
        Assert.Equal((CohortStatus.Enrolled, 1, Start), (row.Status, row.EvaluationCount, row.EnrolledAt));
        Assert.Equal(EnrolmentOutcome.Enrolled, Assert.Single(_h.Decisions("FIXTURE_UCa")).Outcome);
        Assert.Equal(2, row.UploadsSeenAtEnrolment);
        Assert.Equal(1.0, row.UploadsPerWeekAtEnrolment);
    }

    // The history is read just after the decision time, so an upload published in between is a window video:
    // counting it in UploadsSeenAtEnrolment too would count it twice.
    [Fact]
    public async Task Evaluator_UploadAtOrAfterDecisionTime_NotCountedAsHistory()
    {
        _h.Seed(Candidate("FIXTURE_UCa"));
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = ids => Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([.. ids.Select(id => Facts(id, 3))])),
            OnGetUploads = (_, _) => Task.FromResult(Result<UploadsPage>.Success(new UploadsPage(
                [new("FIXTURE_v1", Start.AddDays(-21)), new("FIXTURE_v2", Start), new("FIXTURE_v3", Start.AddMinutes(1))], null))),
        };

        await _h.RunAsync(scripted);

        var row = _h.Row("FIXTURE_UCa");
        Assert.Equal(CohortStatus.Enrolled, row.Status);
        Assert.Equal(1, row.UploadsSeenAtEnrolment);
        Assert.Equal(21, row.AgeAtEnrolmentDays);
    }

    [Fact]
    public async Task Evaluator_QuotaRefusedMidBatch_UnprocessedKeepStatus_NextRunResumesFirst()
    {
        // channels.list + 2 single-page channels + the third channel's first page; its second page is refused.
        _h.Configure(quota: new FormatPredictorQuotaOptions { SharedDailyUnits = 4 });
        var world = SyntheticWorld.FromChannels(
            [Channel("a"), Channel("b"), Channel("c", uploads: 60), Channel("d"), Channel("e")]);
        _h.SeedCandidates(world);
        var recording = new RecordingPublicChannelDataSource(_h.Metered(_h.Fixture(world)));

        var result = await _h.RunAsync(recording);

        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, result.StopCode);
        Assert.All(new[] { "FIXTURE_UCa", "FIXTURE_UCb" }, id => Assert.Equal(CohortStatus.Enrolled, _h.Row(id).Status));
        Assert.All(new[] { "FIXTURE_UCc", "FIXTURE_UCd", "FIXTURE_UCe" }, id =>
            Assert.Equal((CohortStatus.Candidate, 0), (_h.Row(id).Status, _h.Row(id).EvaluationCount)));
        var third = _h.Row("FIXTURE_UCc").Id;
        Assert.DoesNotContain(_h.All<CohortChannelMetadata>(), m => m.CohortChannelId == third);
        Assert.DoesNotContain(_h.All<CohortChannelSnapshot>(), s => s.CohortChannelId == third);

        _h.Configure(quota: new FormatPredictorQuotaOptions { SharedDailyUnits = 4000 });
        recording.ChannelBatches.Clear();
        await _h.RunAsync(recording);
        Assert.Equal("FIXTURE_UCc", recording.ChannelBatches[0][0]);
    }

    [Fact]
    public async Task Evaluator_RateLimited_StopsRun_BucketStillOpen()
    {
        var world = SyntheticWorld.FromChannels([Channel("a")]);
        _h.SeedCandidates(world);
        var fixture = _h.Fixture(world);
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = _ => Task.FromResult(PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.RateLimited)),
        };

        var result = await _h.RunAsync(_h.Metered(scripted));

        Assert.Equal(PublicChannelErrorCodes.RateLimited, result.StopCode);
        Assert.Equal(0, _h.Row("FIXTURE_UCa").EvaluationCount);
        Assert.Equal(QuotaCallOutcome.RateLimited, Assert.Single(_h.All<QuotaLedgerEntry>()).Outcome);

        scripted.OnGetChannels = ids => fixture.GetChannelsAsync(ids, default);
        scripted.OnGetUploads = (playlist, token) => fixture.GetUploadsPageAsync(playlist, token, default);
        await _h.RunAsync(_h.Metered(scripted));
        Assert.Equal(2, scripted.ChannelsCalls);
        Assert.Equal(CohortStatus.Enrolled, _h.Row("FIXTURE_UCa").Status);
    }

    // An outage or a bad key must never use up an enrolment attempt: that would damage the cohort for good.
    [Theory]
    [MemberData(nameof(ErrorCodeData.StepEndings), MemberType = typeof(ErrorCodeData))]
    public async Task Evaluator_EveryStepEnding_StopsRun_NoAttemptsCounted(string code)
    {
        _h.Seed(Candidate("FIXTURE_UCa"), Candidate("FIXTURE_UCb"));
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = _ => Task.FromResult(PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(code)),
        };

        var result = await _h.RunAsync(scripted);

        Assert.Equal(code, result.StopCode);
        Assert.All(_h.All<CohortChannel>(), c => Assert.Equal((CohortStatus.Candidate, 0), (c.Status, c.EvaluationCount)));
        Assert.Empty(_h.All<EnrolmentDecision>());
    }

    [Fact]
    public async Task Evaluator_StratumFull_LaterCandidatesRejected_InFoundOrder_WithoutPaging()
    {
        _h.Configure(new FormatPredictorEnrolmentOptions { StratumTarget = 2 });
        var world = SyntheticWorld.FromChannels([Channel("a"), Channel("b"), Channel("c"), Channel("d"), Channel("e")]);
        _h.Seed(
            Candidate("FIXTURE_UCa"), Candidate("FIXTURE_UCb"), Candidate("FIXTURE_UCc"), Candidate("FIXTURE_UCd"),
            Candidate("FIXTURE_UCe", StratumB),
            new CohortChannel { ChannelId = "UClive1", StratumFormatId = StratumA, Status = CohortStatus.Enrolled, Source = DataSource.YouTubeApi },
            new CohortChannel { ChannelId = "UClive2", StratumFormatId = StratumA, Status = CohortStatus.Enrolled, Source = DataSource.YouTubeApi });
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));

        await _h.RunAsync(recording);

        Assert.Equal(CohortStatus.Enrolled, _h.Row("FIXTURE_UCa").Status);
        Assert.Equal(CohortStatus.Enrolled, _h.Row("FIXTURE_UCb").Status);
        Assert.Equal(CohortStatus.Enrolled, _h.Row("FIXTURE_UCe").Status);
        Assert.All(new[] { "c", "d" }, id =>
        {
            var decision = Assert.Single(_h.Decisions($"FIXTURE_UC{id}"));
            Assert.Equal(EnrolmentRejectionLabel.StratumFull, EnrolmentRejectionLabel.Of(decision.Outcome, decision.Reasons));
            Assert.DoesNotContain($"FIXTURE_UU{id}", recording.UploadPlaylists);
        });
    }

    [Fact]
    public async Task Enrolment_VanishedEnrolledChannel_FreesNoSlot()
    {
        _h.Configure(new FormatPredictorEnrolmentOptions { StratumTarget = 2 });
        var world = SyntheticWorld.FromChannels([Channel("a"), Channel("b"), Channel("c")]);
        _h.SeedCandidates(SyntheticWorld.FromChannels([Channel("a"), Channel("b")]));
        await _h.RunAsync(_h.Fixture(world));
        Assert.All(new[] { "a", "b" }, id => Assert.Equal(CohortStatus.Enrolled, _h.Row($"FIXTURE_UC{id}").Status));
        await using (var db = _h.Factory.CreateDbContext())
        {
            (await db.CohortChannels.SingleAsync(c => c.ChannelId == "FIXTURE_UCa")).Status = CohortStatus.Vanished;
            await db.SaveChangesAsync();
        }

        _h.Seed(Candidate("FIXTURE_UCc"));
        await _h.RunAsync(_h.Fixture(world));

        var decision = Assert.Single(_h.Decisions("FIXTURE_UCc"));
        Assert.Equal(EnrolmentRejectionLabel.StratumFull, EnrolmentRejectionLabel.Of(decision.Outcome, decision.Reasons));
    }

    [Fact]
    public async Task Evaluator_ChannelGoneAtFirstSight_Vanished_NeverAskedAgain()
    {
        var world = SyntheticWorld.FromChannels([Channel("a", uploads: 2, firstUploadDaysAgo: 10, vanishedAt: Start.AddDays(-1))]);
        _h.SeedCandidates(world);
        await _h.RunAsync(_h.Fixture(world));

        var row = _h.Row("FIXTURE_UCa");
        Assert.Equal((CohortStatus.Vanished, null), (row.Status, row.LastConfirmedAt));
        var decision = Assert.Single(_h.Decisions("FIXTURE_UCa"));
        Assert.Equal(EnrolmentOutcome.Vanished, decision.Outcome);
        Assert.Equal(EnrolmentRules.AllNotEvaluated(), decision.Reasons);
        Assert.Empty(_h.All<CohortChannelMetadata>());
        Assert.Empty(_h.All<CohortChannelSnapshot>());

        _h.Clock.Advance(TimeSpan.FromDays(7));
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));
        await _h.RunAsync(recording);
        Assert.Empty(recording.ChannelBatches);
    }

    [Theory]
    [MemberData(nameof(ErrorCodeData.StepEndings), MemberType = typeof(ErrorCodeData))]
    public async Task Evaluator_UploadsStepEnding_StopsRun_NoAttemptCounted(string code)
    {
        _h.Seed(Candidate("FIXTURE_UCa"), Candidate("FIXTURE_UCb"));
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = ids => Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([.. ids.Select(id => Facts(id))])),
            OnGetUploads = (_, _) => Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(code)),
        };

        var result = await _h.RunAsync(scripted);

        Assert.Equal(code, result.StopCode);
        Assert.Equal(1, scripted.UploadsCalls);
        Assert.All(_h.All<CohortChannel>(), c => Assert.Equal((CohortStatus.Candidate, 0), (c.Status, c.EvaluationCount)));
        Assert.Empty(_h.All<EnrolmentDecision>());
    }

    [Fact]
    public async Task Evaluator_UploadsNotFound_IsFailedAttemptNotVanished()
    {
        _h.Seed(Candidate("FIXTURE_UCa"));
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = ids => Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([.. ids.Select(id => Facts(id))])),
            OnGetUploads = (_, _) => Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(PublicChannelErrorCodes.NotFound)),
        };

        var result = await _h.RunAsync(scripted);

        Assert.Equal(1, result.FailedAttempts);
        Assert.Equal((CohortStatus.Candidate, 1), (_h.Row("FIXTURE_UCa").Status, _h.Row("FIXTURE_UCa").EvaluationCount));
        Assert.Empty(_h.All<EnrolmentDecision>());
    }

    // One snapshot per channel per quota day, and the first capture of the day stands.
    [Fact]
    public async Task Evaluator_SnapshotAlreadyTakenToday_NoDuplicate()
    {
        var world = SyntheticWorld.FromChannels([Channel("a", uploads: 2, firstUploadDaysAgo: 10)]);
        var candidate = Candidate("FIXTURE_UCa");
        _h.Seed(candidate, new CohortChannelSnapshot
        {
            CohortChannelId = candidate.Id, CapturedOn = QuotaDay.For(Start), Subscribers = 7, VideoCount = 1,
            CapturedAt = Start.AddMinutes(-30), Source = DataSource.Fixture,
        });

        await _h.RunAsync(_h.Fixture(world));

        Assert.Equal(CohortStatus.Enrolled, _h.Row("FIXTURE_UCa").Status);
        Assert.Equal(7, Assert.Single(_h.All<CohortChannelSnapshot>()).Subscribers);
    }

    [Fact]
    public async Task EveryDecision_CarriesRulesVersion()
    {
        _h.Configure(new FormatPredictorEnrolmentOptions { RulesVersion = "test-v9" });
        var world = SyntheticWorld.Generate(new SyntheticWorldSpec { Seed = 11, Anchor = Start, Queries = ["q"] });
        _h.SeedCandidates(world);

        await _h.RunAsync(_h.Fixture(world));

        var decisions = _h.All<EnrolmentDecision>();
        Assert.NotEmpty(decisions);
        Assert.All(decisions, d => Assert.Equal(("test-v9", DataSource.Fixture), (d.RulesVersion, d.Source)));
        Assert.All(decisions, d => Assert.Equal(EnrolmentRules.EvaluationOrder, d.Reasons.Select(r => r.Rule)));
    }

    private sealed class ThrowWhenMetadataFor(Guid channelId) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<CohortChannelMetadata>().Any(e => e.Entity.CohortChannelId == channelId)
                ? throw new InvalidOperationException("save failed for the middle channel")
                : ValueTask.FromResult(result);
    }
}
