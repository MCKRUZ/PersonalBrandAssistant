using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The collector is the only thing that spends quota on other channels' data. It must do nothing while
// disabled or while retention can't be trusted, settle each quota day once, and survive a failing step.
// Reruns and the pass record are in CollectorPassRunTests.
public class FormatPredictorCollectorServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero); // noon Pacific

    private readonly CollectorTestHost _h = new(Now);

    [Fact]
    public async Task Collector_Disabled_MakesNoCallsAndWritesNothing()
    {
        _h.SeedRetentionRun(Now);
        _h.Options.CurrentValue = new FormatPredictorOptions { Enabled = false };
        await using var provider = _h.Build(typeof(ChannelsLookupStep));
        var collector = _h.Collector(provider);

        Assert.Equal(CollectorPassOutcome.Disabled, await collector.RunPassAsync(default));
        Assert.Equal((0, 0), (_h.SourceResolves, _h.Source.ChannelsCalls));
        Assert.Empty(_h.All<CollectorPassRun>());

        _h.Options.CurrentValue = new FormatPredictorOptions { Enabled = true };
        Assert.Equal(CollectorPassOutcome.Ran, await collector.RunPassAsync(default));
    }

    [Fact]
    public async Task Collector_RetentionUnhealthy_MakesNoCalls_OneRefusalRow_NotAnAttempt()
    {
        await using var provider = _h.Build(typeof(ChannelsLookupStep));
        var collector = _h.Collector(provider);

        Assert.Equal(CollectorPassOutcome.RetentionUnhealthy, await collector.RunPassAsync(default));
        Assert.Equal(CollectorPassOutcome.RetentionUnhealthy, await collector.RunPassAsync(default));
        Assert.Equal((0, 0), (_h.SourceResolves, _h.Source.ChannelsCalls));
        Assert.Contains(_h.Logger.Entries, e => e.Level == LogLevel.Warning
            && e.Message.Contains(PublicChannelErrorCodes.RetentionUnhealthy, StringComparison.Ordinal)
            && e.Message.Contains("no completed retention run", StringComparison.Ordinal));
        var refusal = Assert.Single(_h.All<CollectorRetentionRefusal>());
        Assert.Equal(2, refusal.Count);
        Assert.Contains("no completed retention run", refusal.LastReason, StringComparison.Ordinal);
        Assert.Empty(_h.All<CollectorPassRun>());

        _h.SeedRetentionRun(Now);
        Assert.Equal(CollectorPassOutcome.Ran, await collector.RunPassAsync(default));
        Assert.Equal(1, Assert.Single(_h.All<CollectorPassRun>()).Attempt);
    }

    [Fact]
    public async Task Collector_Enabled_RunsDiscoveryThenEnrolment()
    {
        _h.SeedRetentionRun(Now);
        var stratum = _h.SeedFormat();
        _h.Seed(new CohortChannel
        {
            ChannelId = "FIXTURE_UCfound", StratumFormatId = stratum, FirstFoundAt = Now.AddDays(-1),
            Status = CohortStatus.Candidate, Source = DataSource.Fixture,
        });
        _h.Source.OnSearch = _ =>
        {
            _h.Calls.Add("search");
            return Task.FromResult(Result<SearchPage>.Success(new SearchPage([], null)));
        };
        _h.Source.OnGetChannels = _ =>
        {
            _h.Calls.Add("channels");
            return Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([]));
        };
        await using var provider = _h.Build(typeof(DiscoveryStep), typeof(EnrolmentEvaluator));

        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));

        Assert.Equal(["search", "channels"], _h.Calls);
        Assert.Single(_h.All<EnrolmentDecision>());
        Assert.Equal(["Discovery", "Enrolment"], _h.All<CollectorStepRun>().OrderBy(s => s.EndedAt).Select(s => s.Step));
    }

    // The record, not memory, says the day is settled, so a restarted collector doesn't run it again.
    [Fact]
    public async Task Collector_SettledDay_NotRunAgain_EvenAfterRestart_NextDayRuns()
    {
        _h.SeedRetentionRun(Now);
        await using var provider = _h.Build(typeof(ChannelsLookupStep));

        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));
        Assert.Equal(CollectorPassOutcome.AlreadyRanToday, await _h.Collector(provider).RunPassAsync(default));
        Assert.Equal(1, _h.Source.ChannelsCalls);

        _h.Clock.Advance(TimeSpan.FromHours(13)); // 01:00 Pacific the next day; the retention run is 13 hours old
        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));
        Assert.Equal(2, _h.Source.ChannelsCalls);
    }

    [Fact]
    public async Task Collector_StepThrows_RecordedAsError_LaterStepsStillRun()
    {
        _h.SeedRetentionRun(Now);
        await using var provider = _h.Build(typeof(ThrowingStep), typeof(ChannelsLookupStep));

        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));

        Assert.Equal(1, _h.Source.ChannelsCalls);
        Assert.Contains(_h.Logger.Entries, e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);
        Assert.Equal(StepOutcome.Error, _h.All<CollectorStepRun>().Single(s => s.Step == "Throwing").Ending);
        Assert.NotNull(Assert.Single(_h.All<CollectorPassRun>()).CompletedAt);
    }

    // An HTTP timeout surfaces as a cancellation error although nobody cancelled. It must end the step as
    // Error, never escape and stop the server.
    [Fact]
    public async Task Collector_StrayCancellation_NotShuttingDown_IsAnErrorNotAStop()
    {
        _h.SeedRetentionRun(Now);
        await using var provider = _h.Build(typeof(TimeoutStep), typeof(ChannelsLookupStep));

        Assert.Equal(CollectorPassOutcome.Ran, await _h.Collector(provider).RunPassAsync(default));

        Assert.Equal(1, _h.Source.ChannelsCalls);
        Assert.Equal(StepOutcome.Error, _h.All<CollectorStepRun>().Single(s => s.Step == "Timeout").Ending);
    }

    [Fact]
    public async Task Collector_RealShutdown_Propagates()
    {
        _h.SeedRetentionRun(Now);
        await using var provider = _h.Build(typeof(TimeoutStep));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _h.Collector(provider).RunPassAsync(cts.Token));
    }

    [Fact]
    public async Task Collector_RecordsTheSettingsInForce_NeverAKey()
    {
        _h.SeedRetentionRun(Now);
        _h.Options.CurrentValue = new FormatPredictorOptions
        {
            Enabled = true, ApprovalReference = "case-123", Quota = new FormatPredictorQuotaOptions { SharedDailyUnits = 500 },
        };
        await using var provider = _h.Build(typeof(ChannelsLookupStep));

        await _h.Collector(provider).RunPassAsync(default);

        var settings = Assert.Single(_h.All<CollectorPassRun>()).Settings;
        Assert.Equal("500", settings["SharedDailyUnits"]);
        Assert.Equal("true", settings["ApprovalReferenceSet"]);
        Assert.DoesNotContain(settings.Values, v => v.Contains("case-123", StringComparison.Ordinal));
    }

    /// <summary>Stands in for enrolment: a second step that spends from the Shared bucket.</summary>
    private sealed class ChannelsLookupStep(IPublicChannelDataSource source) : ICollectorStep
    {
        public string Name => "ChannelsLookup";

        public async Task<StepOutcome> RunAsync(CancellationToken ct)
        {
            await source.GetChannelsAsync(["FIXTURE_UC1"], ct);
            return new StepOutcome(StepOutcome.Finished, 1, 1, 0);
        }
    }

    private sealed class ThrowingStep : ICollectorStep
    {
        public string Name => "Throwing";

        public Task<StepOutcome> RunAsync(CancellationToken ct) => throw new InvalidOperationException("step failed");
    }

    private sealed class TimeoutStep : ICollectorStep
    {
        public string Name => "Timeout";

        public Task<StepOutcome> RunAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
        }
    }
}
