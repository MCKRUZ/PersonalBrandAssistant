using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The live source is only ever built by the factory, as Gate(RetryTransient(Meter(client))). These tests go
// through the real container, so they prove the order: unapproved sends and reserves nothing; an outage is
// tried twice, each try metered; a second failure stops the step without splitting.
public class YouTubeLiveChainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 19, 0, 0, TimeSpan.Zero);

    private sealed class Chain : IAsyncDisposable
    {
        public required ServiceProvider Provider { get; init; }
        public required AsyncServiceScope Scope { get; init; }
        public required InMemoryContextFactory Db { get; init; }
        public required FakeYouTubeHandler Http { get; init; }
        public IPublicChannelDataSource Source => Scope.ServiceProvider.GetRequiredService<IPublicChannelDataSource>();

        public int LedgerRows()
        {
            using var db = Db.CreateDbContext();
            return db.QuotaLedgerEntries.Count();
        }

        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            await Provider.DisposeAsync();
        }
    }

    private static Chain Build(FakeYouTubeHandler http, bool approved, TimeSpan? timeout = null)
    {
        var db = new InMemoryContextFactory();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new TestClock(Now));
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddSingleton<IDbContextFactory<ApplicationDbContext>>(db);
        services.AddKeyedSingleton<Google.Apis.Http.IHttpClientFactory>(YouTubePublicChannelDataSource.ServiceKey,
            new FakeYouTubeHttpFactory(http));
        services.AddFormatPredictorDependencies(FormatPredictorCompositionTests.Configuration(new()
        {
            ["FormatPredictor:Source"] = "YouTubeApi",
            ["FormatPredictor:Enabled"] = "true",
            ["FormatPredictor:DerivedMetricsApproved"] = approved ? "true" : "false",
            ["FormatPredictor:ApprovalReference"] = approved ? "FIXTURE approval 1" : "",
            [YouTubePublicChannelDataSource.ApiKeySetting] = LiveClientHarness.Key,
        }));
        if (timeout is { } t)
        {
            // Registered last, so it replaces the default 30-second service for this test.
            services.AddKeyedSingleton(YouTubePublicChannelDataSource.ServiceKey, (_, _) =>
                YouTubePublicChannelDataSource.CreateService(LiveClientHarness.Key, new FakeYouTubeHttpFactory(http), t));
        }

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        return new Chain { Provider = provider, Scope = provider.CreateAsyncScope(), Db = db, Http = http };
    }

    [Fact]
    public async Task Factory_LiveSource_IsGateThenRetryThenMeterThenClient()
    {
        await using var chain = Build(FakeYouTubeHandler.Forbidden(), approved: false);

        var gate = Assert.IsType<ApprovalGatedPublicChannelDataSource>(chain.Source);
        var retry = Assert.IsType<RetryTransientPublicChannelDataSource>(gate.Inner);
        var meter = Assert.IsType<MeteredPublicChannelDataSource>(retry.Inner);
        Assert.IsType<YouTubePublicChannelDataSource>(meter.Inner);
        Assert.Equal(DataSource.YouTubeApi, chain.Source.Source);
    }

    [Fact]
    public async Task Unapproved_EveryMethod_NotApproved_NoRequestNoReservation()
    {
        await using var chain = Build(FakeYouTubeHandler.Forbidden(), approved: false);
        var source = chain.Source;

        Result[] results =
        [
            await source.SearchVideosAsync(new SearchRequest("q", Now.AddDays(-7), null), default),
            await source.GetChannelsAsync(["FIXTURE_C1"], default),
            await source.GetUploadsPageAsync("FIXTURE_UU1", null, default),
            await source.GetVideoStatsAsync(["FIXTURE_V1"], default),
            await source.GetVideoDetailsAsync(["FIXTURE_V1"], default),
        ];

        Assert.All(results, r => Assert.Equal(PublicChannelErrorCodes.NotApproved, PublicChannelErrorCodes.CodeOf(r)));
        Assert.Empty(chain.Http.Requests);
        Assert.Equal(0, chain.LedgerRows());
    }

    [Fact]
    public async Task Approved_Success_IsOneRequestAndOneLedgerRow()
    {
        await using var chain = Build(FakeYouTubeHandler.Ok(new { items = Array.Empty<object>() }), approved: true);

        var result = await chain.Source.GetChannelsAsync(["FIXTURE_C1"], default);

        Assert.True(result.IsSuccess);
        Assert.Single(chain.Http.Requests);
        Assert.Equal(1, chain.LedgerRows());
    }

    [Fact]
    public async Task Approved_ServerError_IsTriedTwice_EachTryMetered()
    {
        await using var chain = Build(FakeYouTubeHandler.Error(503, "backendError"), approved: true);

        var result = await chain.Source.GetChannelsAsync(["FIXTURE_C1"], default);

        Assert.Equal(PublicChannelErrorCodes.Transient, PublicChannelErrorCodes.CodeOf(result));
        Assert.Equal(2, chain.Http.Requests.Count);
        Assert.Equal(2, chain.LedgerRows());
    }

    [Fact]
    public async Task Approved_BadRequest_IsNotRetriedHere()
    {
        await using var chain = Build(FakeYouTubeHandler.Error(400, "invalidParameter"), approved: true);

        var result = await chain.Source.GetVideoDetailsAsync(["FIXTURE_V1"], default);

        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(result));
        Assert.Single(chain.Http.Requests);
    }

    // When Google hangs, one 50-ID batch must cost two timed-out requests, not the ~198 a split would send.
    [Fact]
    public async Task Approved_HangingGoogle_OneRetryThenTheStepStops_NoSplit()
    {
        await using var chain = Build(FakeYouTubeHandler.Hanging(), approved: true, TimeSpan.FromMilliseconds(150));
        var source = chain.Source;
        var ids = Enumerable.Range(0, 50).Select(i => $"FIXTURE_V{i}").ToList();

        var outcome = await SplittingBatchCaller.CallAsync(ids, source.GetVideoStatsAsync, v => v.VideoId,
            NullLogger.Instance, default);

        Assert.Equal(PublicChannelErrorCodes.Transient, outcome.StopCode);
        Assert.Equal(50, outcome.Failed.Count);
        Assert.Equal(2, chain.Http.Requests.Count);
    }
}
