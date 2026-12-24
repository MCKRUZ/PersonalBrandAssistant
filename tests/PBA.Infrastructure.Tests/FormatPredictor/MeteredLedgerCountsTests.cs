using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 6, section 5.1: the share of IDs YouTube silently leaves out is measured from the ledger, so the counts
// must never overstate what came back, and each row must say which step spent it.
public class MeteredLedgerCountsTests
{
    private readonly InMemoryContextFactory _factory = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 7, 15, 19, 0, 0, TimeSpan.Zero));
    private readonly ScriptedPublicChannelDataSource _inner = new();
    private readonly CollectorStepContext _step = new() { Current = "Tracking" };

    private MeteredPublicChannelDataSource Meter()
    {
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions());
        return new(_inner, new QuotaGuard(_factory, options, _clock),
            new PerMinutePacer(options, _clock, (_, _) => Task.CompletedTask),
            NullLogger<MeteredPublicChannelDataSource>.Instance, _step);
    }

    private QuotaLedgerEntry Row()
    {
        using var db = _factory.CreateDbContext();
        return db.QuotaLedgerEntries.AsNoTracking().Single();
    }

    private static VideoStats Stats(string id) => new(id, DateTimeOffset.UnixEpoch, 60, 10, null, null);

    [Fact]
    public async Task Batch_CountsDistinctRequested_AndOnlyRequestedThatCameBack()
    {
        _inner.OnGetVideoStats = _ => Task.FromResult(Result<IReadOnlyList<VideoStats>>.Success(
            [Stats("FIXTURE_v1"), Stats("FIXTURE_v1"), Stats("FIXTURE_unasked")]));

        await Meter().GetVideoStatsAsync(["FIXTURE_v1", "FIXTURE_v1", "FIXTURE_v2", "FIXTURE_v3"], default);

        var row = Row();
        Assert.Equal((3, 1), (row.Requested, row.Returned));
        Assert.Equal("Tracking", row.Step);
    }

    [Fact]
    public async Task Batch_NotFound_NoneCameBack()
    {
        _inner.OnGetVideoDetails = _ => Task.FromResult(
            PublicChannelErrorCodes.Failure<IReadOnlyList<VideoDetails>>(PublicChannelErrorCodes.NotFound));

        await Meter().GetVideoDetailsAsync(["FIXTURE_v1", "FIXTURE_v2"], default);

        Assert.Equal((2, 0), (Row().Requested, Row().Returned));
    }

    [Fact]
    public async Task Batch_OtherFailure_ReturnedUnknown()
    {
        _inner.OnGetChannels = _ => Task.FromResult(
            PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.Transient));

        await Meter().GetChannelsAsync(["FIXTURE_UC1"], default);

        Assert.Equal((1, (int?)null), (Row().Requested, Row().Returned));
    }

    // Changed in slice 6 step 3: a search now records its hits (the live-week report's search yield), still
    // with no Requested, because it asks for no IDs. An uploads page still records nothing.
    [Fact]
    public async Task Search_RecordsHitsOnly_UploadsRecordNothing()
    {
        _inner.OnSearch = _ => Task.FromResult(Result<SearchPage>.Success(
            new SearchPage([new SearchHit("FIXTURE_V1", "FIXTURE_C1"), new SearchHit("FIXTURE_V2", "FIXTURE_C1")], null)));
        _inner.OnGetUploads = (_, _) => Task.FromResult(Result<UploadsPage>.Success(new UploadsPage([], null)));

        await Meter().SearchVideosAsync(new SearchRequest("q", DateTimeOffset.UnixEpoch, null), default);
        Assert.Equal(((int?)null, (int?)2, "Tracking"), (Row().Requested, Row().Returned, Row().Step));

        await using (var db = _factory.CreateDbContext())
        {
            db.QuotaLedgerEntries.RemoveRange(db.QuotaLedgerEntries);
            await db.SaveChangesAsync();
        }

        await Meter().GetUploadsPageAsync("FIXTURE_UU1", null, default);
        Assert.Equal(((int?)null, (int?)null), (Row().Requested, Row().Returned));
    }

    [Fact]
    public async Task Search_Failed_RecordsNoHits()
    {
        _inner.OnSearch = _ => Task.FromResult(PublicChannelErrorCodes.Failure<SearchPage>(PublicChannelErrorCodes.Upstream));

        await Meter().SearchVideosAsync(new SearchRequest("q", DateTimeOffset.UnixEpoch, null), default);

        Assert.Equal(((int?)null, (int?)null), (Row().Requested, Row().Returned));
    }
}
