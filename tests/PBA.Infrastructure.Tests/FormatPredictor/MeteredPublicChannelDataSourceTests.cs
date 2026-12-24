using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The meter must leave a ledger row for every call it lets through, written before the call goes out,
// and it must never let a refused or closed bucket reach the source.
public class MeteredPublicChannelDataSourceTests
{
    private readonly InMemoryContextFactory _factory = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 7, 15, 19, 0, 0, TimeSpan.Zero));
    private readonly ScriptedPublicChannelDataSource _inner = new();
    private readonly List<TimeSpan> _delays = [];
    private Func<TimeSpan, CancellationToken, Task>? _delay;

    private MeteredPublicChannelDataSource Meter(int search = 90, int shared = 4000, int perMinute = 600, int stats = 5000)
    {
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions
        {
            Quota = new FormatPredictorQuotaOptions
            {
                SearchDailyCalls = search, SharedDailyUnits = shared,
                BatchGetStatsPerMinute = perMinute, BatchGetStatsDailyCalls = stats,
            },
        });
        return new(_inner, new QuotaGuard(_factory, options, _clock), Pacer(options),
            NullLogger<MeteredPublicChannelDataSource>.Instance);
    }

    private PerMinutePacer Pacer(TestOptionsMonitor<FormatPredictorOptions> options) =>
        new(options, _clock, _delay ?? ((d, _) =>
        {
            _delays.Add(d);
            _clock.Advance(d);
            return Task.CompletedTask;
        }));

    private static SearchRequest Search() => new("q", DateTimeOffset.UnixEpoch, null);

    private List<QuotaLedgerEntry> Ledger()
    {
        using var db = _factory.CreateDbContext();
        return db.QuotaLedgerEntries.AsNoTracking().ToList();
    }

    [Fact]
    public async Task Reserve_CommitsLedgerRowBeforeInnerCall()
    {
        List<QuotaLedgerEntry>? seenDuringCall = null;
        _inner.DuringCall = () =>
        {
            seenDuringCall = Ledger();
            return Task.CompletedTask;
        };

        await Meter().GetChannelsAsync(["FIXTURE_UC1"], default);

        var during = Assert.Single(seenDuringCall!);
        Assert.Equal(QuotaCallOutcome.Reserved, during.Outcome);
        Assert.Equal("channels.list", during.Method);
        Assert.Equal(QuotaCallOutcome.Succeeded, Ledger().Single().Outcome);
    }

    [Fact]
    public async Task Metered_CeilingReached_InnerNotCalled()
    {
        var meter = Meter(search: 1);
        await meter.SearchVideosAsync(Search(), default);

        var refused = await meter.SearchVideosAsync(Search(), default);

        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, PublicChannelErrorCodes.CodeOf(refused));
        Assert.Equal(1, _inner.SearchCalls);
        Assert.Single(Ledger());
    }

    [Fact]
    public async Task SuccessfulCall_RowMarkedSucceeded()
    {
        var meter = Meter();

        await meter.SearchVideosAsync(Search(), default);
        await meter.GetChannelsAsync(["FIXTURE_UC1"], default);
        await meter.GetUploadsPageAsync("FIXTURE_UU1", null, default);

        var rows = Ledger().OrderBy(r => r.Method, StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            ("channels.list", QuotaBucket.Shared), ("playlistItems.list", QuotaBucket.Shared), ("search.list", QuotaBucket.Search),
        ], rows.Select(r => (r.Method, r.Bucket)));
        Assert.All(rows, r =>
        {
            Assert.Equal(1, r.Units);
            Assert.Equal(QuotaCallOutcome.Succeeded, r.Outcome);
            Assert.Equal(DataSource.Fixture, r.Source);
        });
    }

    // QuotaRefused and NotApproved never reach the inner source in production, but the mapping must still hold.
    [Theory]
    [InlineData(PublicChannelErrorCodes.Upstream, QuotaCallOutcome.Failed)]
    [InlineData(PublicChannelErrorCodes.NotFound, QuotaCallOutcome.Failed)]
    [InlineData(PublicChannelErrorCodes.Transient, QuotaCallOutcome.Failed)]
    [InlineData(PublicChannelErrorCodes.Misconfigured, QuotaCallOutcome.Failed)]
    [InlineData(PublicChannelErrorCodes.RateLimited, QuotaCallOutcome.RateLimited)]
    [InlineData(PublicChannelErrorCodes.QuotaExceeded, QuotaCallOutcome.QuotaExceeded)]
    public async Task InnerFailure_RowOutcomeFollowsCode(string code, QuotaCallOutcome expected)
    {
        var failure = PublicChannelErrorCodes.Failure<UploadsPage>(code, "detail");
        _inner.OnGetUploads = (_, _) => Task.FromResult(failure);

        var result = await Meter().GetUploadsPageAsync("FIXTURE_UU1", null, default);

        Assert.Same(failure, result);
        Assert.Equal(expected, Ledger().Single().Outcome);
    }

    [Fact]
    public async Task QuotaExceeded_ClosesOnlyThatBucket_ForRestOfDay()
    {
        _inner.OnSearch = _ => Task.FromResult(PublicChannelErrorCodes.Failure<SearchPage>(PublicChannelErrorCodes.QuotaExceeded));
        var meter = Meter();

        var first = await meter.SearchVideosAsync(Search(), default);
        var second = await meter.SearchVideosAsync(Search(), default);
        var channels = await meter.GetChannelsAsync(["FIXTURE_UC1"], default);

        Assert.Equal(PublicChannelErrorCodes.QuotaExceeded, PublicChannelErrorCodes.CodeOf(first));
        Assert.Equal(PublicChannelErrorCodes.QuotaExceeded, PublicChannelErrorCodes.CodeOf(second));
        Assert.Equal(1, _inner.SearchCalls);
        Assert.Equal(QuotaCallOutcome.QuotaExceeded, Ledger().Single(r => r.Bucket == QuotaBucket.Search).Outcome);
        Assert.True(channels.IsSuccess);
        Assert.Equal(1, _inner.ChannelsCalls);
    }

    [Fact]
    public async Task RateLimited_DoesNotCloseBucket()
    {
        var next = ScriptedPublicChannelDataSource.Sequence(
            PublicChannelErrorCodes.Failure<SearchPage>(PublicChannelErrorCodes.RateLimited),
            Result<SearchPage>.Success(new SearchPage([], null)));
        _inner.OnSearch = _ => next();
        var meter = Meter();

        var first = await meter.SearchVideosAsync(Search(), default);
        var second = await meter.SearchVideosAsync(Search(), default);

        Assert.Equal(PublicChannelErrorCodes.RateLimited, PublicChannelErrorCodes.CodeOf(first));
        Assert.True(second.IsSuccess);
        Assert.Equal(2, _inner.SearchCalls);
        Assert.Equal([QuotaCallOutcome.Succeeded, QuotaCallOutcome.RateLimited],
            Ledger().OrderBy(r => r.Outcome).Select(r => r.Outcome));
    }

    [Fact]
    public async Task InnerThrows_RowMarkedFailedAndRethrown()
    {
        var boom = new HttpRequestException("network down");
        _inner.OnGetChannels = _ => throw boom;
        var meter = Meter();

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => meter.GetChannelsAsync(["FIXTURE_UC1"], default));

        Assert.Same(boom, thrown);
        Assert.Equal(QuotaCallOutcome.Failed, Ledger().Single().Outcome);
    }

    [Fact]
    public async Task InnerCancelled_RowStillMarkedFailed()
    {
        using var cts = new CancellationTokenSource();
        _inner.OnGetChannels = _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() => Meter().GetChannelsAsync(["FIXTURE_UC1"], cts.Token));

        Assert.Equal(QuotaCallOutcome.Failed, Ledger().Single().Outcome);
    }

    [Fact]
    public async Task CallerFailure_DoesNotLoseLedgerRows()
    {
        await using var caller = _factory.CreateDbContext(o => o.AddInterceptors(new ThrowingSaveInterceptor()));
        caller.FormatDefinitions.Add(new FormatDefinition { Key = "unrelated", Name = "Unrelated", Description = "x" });

        await Meter().GetChannelsAsync(["FIXTURE_UC1"], default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => caller.SaveChangesAsync());
        caller.ChangeTracker.Clear();

        Assert.Equal(QuotaCallOutcome.Succeeded, Ledger().Single().Outcome);
        await using var fresh = _factory.CreateDbContext();
        Assert.Empty(fresh.FormatDefinitions);
    }

    // If the ledger write also fails (the database is down), the caller must still see why the call failed.
    [Fact]
    public async Task InnerThrows_AndLedgerWriteFails_OriginalExceptionSurfaces()
    {
        var guard = new Mock<IQuotaGuard>();
        guard.Setup(g => g.ReserveAsync(It.IsAny<QuotaBucket>(), It.IsAny<string>(), It.IsAny<int>(),
                It.IsAny<DataSource>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        guard.Setup(g => g.CompleteAsync(It.IsAny<Guid>(), It.IsAny<QuotaCallOutcome>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("ledger unreachable"));
        _inner.OnGetChannels = _ => throw new HttpRequestException("upstream reset");
        var logger = new ListLogger<MeteredPublicChannelDataSource>();
        var meter = new MeteredPublicChannelDataSource(_inner, guard.Object,
            Pacer(new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions())), logger);

        await Assert.ThrowsAsync<HttpRequestException>(() => meter.GetChannelsAsync(["FIXTURE_UC1"], default));

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Exception is TimeoutException);
    }

    [Fact]
    public async Task Metered_VideoStats_OneBatchGetStatsCallLedgered()
    {
        var inner = Result<IReadOnlyList<VideoStats>>.Success(
            [new VideoStats("FIXTURE_v1", _clock.GetUtcNow().AddDays(-1), 60, 10, 1, 1)]);
        _inner.OnGetVideoStats = _ => Task.FromResult(inner);

        var result = await Meter().GetVideoStatsAsync(["FIXTURE_v1"], default);

        Assert.Same(inner, result);
        var row = Assert.Single(Ledger());
        Assert.Equal((QuotaBucket.BatchGetStats, "videos.batchGetStats", 1, QuotaCallOutcome.Succeeded),
            (row.Bucket, row.Method, row.Units, row.Outcome));
    }

    [Fact]
    public async Task Metered_VideoDetails_OneSharedUnitLedgered()
    {
        var inner = Result<IReadOnlyList<VideoDetails>>.Success([new VideoDetails("FIXTURE_v1", "t", false, "22")]);
        _inner.OnGetVideoDetails = _ => Task.FromResult(inner);

        var result = await Meter().GetVideoDetailsAsync(["FIXTURE_v1"], default);

        Assert.Same(inner, result);
        var row = Assert.Single(Ledger());
        Assert.Equal((QuotaBucket.Shared, "videos.list", 1, QuotaCallOutcome.Succeeded),
            (row.Bucket, row.Method, row.Units, row.Outcome));
    }

    // NotFound means "every id omitted" to tracking, but Google still charged for the call.
    [Fact]
    public async Task Metered_VideoStatsNotFound_LedgerFailed_ResultPassedThrough()
    {
        var failure = PublicChannelErrorCodes.Failure<IReadOnlyList<VideoStats>>(PublicChannelErrorCodes.NotFound, "all omitted");
        _inner.OnGetVideoStats = _ => Task.FromResult(failure);

        var result = await Meter().GetVideoStatsAsync(["FIXTURE_v1"], default);

        Assert.Same(failure, result);
        Assert.Equal(QuotaCallOutcome.Failed, Ledger().Single().Outcome);
    }

    [Fact]
    public async Task Metered_BatchStatsCeilingReached_InnerNotCalled_SharedStillServed()
    {
        var meter = Meter(stats: 1);
        await meter.GetVideoStatsAsync(["FIXTURE_v1"], default);

        var refused = await meter.GetVideoStatsAsync(["FIXTURE_v1"], default);
        var details = await meter.GetVideoDetailsAsync(["FIXTURE_v1"], default);

        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, PublicChannelErrorCodes.CodeOf(refused));
        Assert.Equal(1, _inner.VideoStatsCalls);
        Assert.True(details.IsSuccess);
        Assert.Equal(1, _inner.VideoDetailsCalls);
    }

    [Fact]
    public async Task Metered_PacerWaiting_NoLedgerRowYet_OtherBucketsProceed()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _delay = (d, _) =>
        {
            _delays.Add(d);
            return release.Task.ContinueWith(_ => _clock.Advance(d), TaskScheduler.Default);
        };
        var meter = Meter(perMinute: 1);
        await meter.GetVideoStatsAsync(["FIXTURE_v1"], default);

        var waiting = meter.GetVideoStatsAsync(["FIXTURE_v2"], default);

        Assert.False(waiting.IsCompleted);
        Assert.Single(Ledger(), r => r.Method == "videos.batchGetStats");
        Assert.True((await meter.GetChannelsAsync(["FIXTURE_UC1"], default)).IsSuccess);
        Assert.True((await meter.GetVideoDetailsAsync(["FIXTURE_v1"], default)).IsSuccess);
        Assert.False(waiting.IsCompleted);

        release.SetResult();
        Assert.True((await waiting).IsSuccess);
        Assert.Equal(2, Ledger().Count(r => r.Method == "videos.batchGetStats"));
        Assert.Equal([TimeSpan.FromMinutes(1)], _delays);
    }

    [Fact]
    public async Task Metered_SharedAndSearchCalls_NeverPaced()
    {
        var meter = Meter(perMinute: 1);

        for (var i = 0; i < 5; i++)
        {
            await meter.GetChannelsAsync(["FIXTURE_UC1"], default);
            await meter.GetVideoDetailsAsync(["FIXTURE_v1"], default);
        }

        await meter.SearchVideosAsync(Search(), default);
        await meter.SearchVideosAsync(Search(), default);

        Assert.Empty(_delays);
        Assert.Equal(12, Ledger().Count);
    }

    private sealed class ThrowingSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("caller save failed");
    }
}
