using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Discovery is the only search-quota consumer and the only way a channel enters the cohort. Every search
// must be recorded exactly, date order is the only order, and one failure must never lose the rest.
public class DiscoveryStepTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero);

    private readonly InMemoryContextFactory _factory = new();
    private readonly TestClock _clock = new(Now);
    private readonly ScriptedPublicChannelDataSource _source = new();

    private static Result<SearchPage> Page(string? next, params (string Video, string Channel)[] hits) =>
        Result<SearchPage>.Success(new SearchPage([.. hits.Select(h => new SearchHit(h.Video, h.Channel))], next));

    private static FormatDefinition Format(string key, bool active = true, params string[] queries) => new()
    {
        Key = key, Name = key, Description = key, IsActive = active, CreatedAt = Now,
        SearchQueries = queries.Length == 0 ? [$"{key} query"] : queries,
    };

    private void Seed(params object[] rows)
    {
        using var db = _factory.CreateDbContext();
        db.AddRange(rows);
        db.SaveChanges();
    }

    private async Task RunAsync(int searchCalls = 90, int stratumTarget = 50, ApplicationDbContext? context = null)
    {
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions
        {
            Quota = new FormatPredictorQuotaOptions { SearchDailyCalls = searchCalls },
            Enrolment = new FormatPredictorEnrolmentOptions { StratumTarget = stratumTarget },
        });
        await using var db = context ?? _factory.CreateDbContext();
        await new DiscoveryStep(db, _source, options, _clock, NullLogger<DiscoveryStep>.Instance).RunAsync(default);
    }

    private List<T> All<T>() where T : class
    {
        using var db = _factory.CreateDbContext();
        return [.. db.Set<T>().AsNoTracking()];
    }

    private static CohortChannel Enrolled(Guid formatId, string channelId, DataSource source = DataSource.Fixture) => new()
    {
        ChannelId = channelId, StratumFormatId = formatId, Status = CohortStatus.Enrolled, FirstFoundAt = Now.AddDays(-3),
        EnrolledAt = Now.AddDays(-2), Source = source,
    };

    [Fact]
    public async Task Discovery_EveryHitRecordedWithQueryRankTime()
    {
        var format = Format("a");
        Seed(format, Enrolled(format.Id, "FIXTURE_UCknown"));
        _source.OnSearch = _ => Task.FromResult(Page(null, ("FIXTURE_v1", "FIXTURE_UCnew"), ("FIXTURE_v2", "FIXTURE_UCknown")));

        await RunAsync();

        var run = Assert.Single(All<DiscoveryRun>());
        Assert.Equal((format.Id, "a query", Now.AddDays(-7), Now, 2, DataSource.Fixture),
            (run.FormatDefinitionId, run.Query, run.PublishedAfter, run.RanAt, run.ResultCount, run.Source));
        var hits = All<DiscoveryHit>().OrderBy(h => h.Rank).ToList();
        Assert.Equal([(1, "FIXTURE_v1", "FIXTURE_UCnew"), (2, "FIXTURE_v2", "FIXTURE_UCknown")],
            hits.Select(h => (h.Rank, h.VideoId, h.ChannelId)));
        Assert.All(hits, h => Assert.Equal((run.Id, Now, DataSource.Fixture), (h.DiscoveryRunId, h.FoundAt, h.Source)));
    }

    [Fact]
    public async Task Discovery_AlwaysDateOrder()
    {
        Seed(Format("a"));
        var requests = new List<SearchRequest>();
        _source.OnSearch = r =>
        {
            requests.Add(r);
            return Task.FromResult(Page(null));
        };

        await RunAsync();

        Assert.Equal(Now.AddDays(-7), Assert.Single(requests).PublishedAfter);
        var properties = typeof(SearchRequest).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["PageToken", "PublishedAfter", "Query"], properties);
    }

    [Fact]
    public async Task Discovery_NewChannelBecomesCandidate_StratumIsFirstFindingFormat()
    {
        var (first, second) = (Format("a"), Format("b"));
        var enrolled = Enrolled(second.Id, "FIXTURE_UCenrolled");
        Seed(first, second, enrolled);
        _source.OnSearch = _ => Task.FromResult(Page(null, ("FIXTURE_v1", "FIXTURE_UCx"), ("FIXTURE_v2", "FIXTURE_UCenrolled")));

        await RunAsync();

        var channels = All<CohortChannel>().ToDictionary(c => c.ChannelId);
        var x = channels["FIXTURE_UCx"];
        Assert.Equal((first.Id, CohortStatus.Candidate, Now, DataSource.Fixture, 0),
            (x.StratumFormatId, x.Status, x.FirstFoundAt, x.Source, x.EvaluationCount));
        Assert.Null(x.NextEvaluationAt);
        Assert.Null(x.LastConfirmedAt);
        var untouched = channels["FIXTURE_UCenrolled"];
        Assert.Equal((CohortStatus.Enrolled, enrolled.FirstFoundAt), (untouched.Status, untouched.FirstFoundAt));
        Assert.Equal(2, channels.Count);
    }

    private static QuotaLedgerEntry Spend(DateTimeOffset at, DataSource source, QuotaCallOutcome outcome) => new()
    {
        QuotaDay = QuotaDay.For(at), Bucket = QuotaBucket.Search, Method = "search.list", Units = 1, Source = source,
        Outcome = outcome, At = at,
    };

    [Fact]
    public async Task Discovery_BudgetIsCeilingMinusTodaysSearchSpend()
    {
        Seed(Format("a"),
            Spend(Now, DataSource.Fixture, QuotaCallOutcome.Succeeded),
            Spend(Now, DataSource.Fixture, QuotaCallOutcome.Failed),
            Spend(Now, DataSource.Fixture, QuotaCallOutcome.Reserved),
            Spend(Now, DataSource.YouTubeApi, QuotaCallOutcome.Succeeded),
            Spend(Now.AddDays(-1), DataSource.Fixture, QuotaCallOutcome.Succeeded));
        _source.OnSearch = _ => Task.FromResult(Page("more"));

        await RunAsync(searchCalls: 10);

        Assert.Equal(7, _source.SearchCalls);
    }

    [Fact]
    public async Task Discovery_BucketClosedToday_MakesNoCalls()
    {
        Seed(Format("a"), Spend(Now, DataSource.Fixture, QuotaCallOutcome.QuotaExceeded));

        await RunAsync(searchCalls: 10);

        Assert.Equal(0, _source.SearchCalls);
    }

    [Theory]
    [InlineData(PublicChannelErrorCodes.QuotaRefused)]
    [InlineData(PublicChannelErrorCodes.QuotaExceeded)]
    [InlineData(PublicChannelErrorCodes.RateLimited)]
    [InlineData(PublicChannelErrorCodes.NotApproved)]
    public async Task Discovery_SearchQuotaCodes_StopStep_NoRunWritten(string code)
    {
        Seed(Format("a"), Format("b"));
        _source.OnSearch = _ => Task.FromResult(PublicChannelErrorCodes.Failure<SearchPage>(code));

        await RunAsync(searchCalls: 2);

        Assert.Equal(1, _source.SearchCalls);
        Assert.Empty(All<DiscoveryRun>());
        Assert.Empty(All<DiscoveryHit>());
        Assert.Empty(All<CohortChannel>());
    }

    [Theory]
    [InlineData(PublicChannelErrorCodes.Upstream)]
    [InlineData(PublicChannelErrorCodes.NotFound)]
    public async Task Discovery_UpstreamFailure_SkipsSearch_OthersRecorded(string code)
    {
        var (a, b) = (Format("a"), Format("b"));
        Seed(a, b);
        var queries = new List<string>();
        _source.OnSearch = r =>
        {
            queries.Add(r.Query);
            return Task.FromResult(r.Query == "a query"
                ? PublicChannelErrorCodes.Failure<SearchPage>(code)
                : Page(null, ("FIXTURE_v1", "FIXTURE_UCb")));
        };

        await RunAsync(searchCalls: 6);

        Assert.Equal(["a query", "b query"], queries);
        var run = Assert.Single(All<DiscoveryRun>());
        Assert.Equal(b.Id, run.FormatDefinitionId);
        Assert.Single(All<DiscoveryHit>());
        Assert.Equal(b.Id, Assert.Single(All<CohortChannel>()).StratumFormatId);
    }

    [Fact]
    public async Task Discovery_SaveFailsForOneCall_LaterCallsStillRecorded()
    {
        Seed(Format("a"), Format("b"));
        _source.OnSearch = r => Task.FromResult(r.Query == "a query"
            ? Page(null, ("FIXTURE_v1", "FIXTURE_UCa"))
            : Page(null, ("FIXTURE_v2", "FIXTURE_UCb")));
        var context = _factory.CreateDbContext(o => o.AddInterceptors(new FailFirstSave()));

        await RunAsync(searchCalls: 2, context: context);

        Assert.Equal("b query", Assert.Single(All<DiscoveryRun>()).Query);
        Assert.Equal("FIXTURE_v2", Assert.Single(All<DiscoveryHit>()).VideoId);
        Assert.Equal("FIXTURE_UCb", Assert.Single(All<CohortChannel>()).ChannelId);
    }

    [Fact]
    public async Task Discovery_ExtraRoundFollowsPageToken_StopsWhenQueryExhausted()
    {
        Seed(Format("a"));
        var tokens = new List<string?>();
        _source.OnSearch = r =>
        {
            tokens.Add(r.PageToken);
            return Task.FromResult(r.PageToken is null ? Page("t1") : Page(null));
        };

        await RunAsync(searchCalls: 3);

        Assert.Equal([null, "t1"], tokens);
        Assert.Equal(2, All<DiscoveryRun>().Count);
    }

    // A page that could not be saved is lost. Following its token would skip it for good, and re-fetching it
    // would spend scarce search calls, so that query rests until tomorrow's pass starts it again from page one.
    [Fact]
    public async Task Discovery_PageNotSaved_QueryNotPagedFurtherThisPass()
    {
        Seed(Format("a"));
        var tokens = new List<string?>();
        _source.OnSearch = r =>
        {
            tokens.Add(r.PageToken);
            return Task.FromResult(Page("t" + (tokens.Count), ("FIXTURE_v" + tokens.Count, "FIXTURE_UC" + tokens.Count)));
        };
        var context = _factory.CreateDbContext(o => o.AddInterceptors(new FailFirstSave()));

        await RunAsync(searchCalls: 3, context: context);

        Assert.Equal([null], tokens);
        Assert.Empty(All<DiscoveryRun>());
    }

    [Fact]
    public async Task Discovery_InactiveFormat_NeverSearched()
    {
        Seed(Format("inactive", active: false), Format("active"));
        var queries = new List<string>();
        _source.OnSearch = r =>
        {
            queries.Add(r.Query);
            return Task.FromResult(Page(null));
        };

        await RunAsync();

        Assert.Equal(["active query"], queries);
    }

    [Fact]
    public async Task Discovery_StratumCounts_FilteredByActiveSource()
    {
        var (a, b) = (Format("a"), Format("b"));
        Seed(a, b,
            Enrolled(a.Id, "UClive1", DataSource.YouTubeApi), Enrolled(a.Id, "UClive2", DataSource.YouTubeApi),
            Enrolled(b.Id, "FIXTURE_UC1"), Enrolled(b.Id, "FIXTURE_UC2"));
        var queries = new List<string>();
        _source.OnSearch = r =>
        {
            queries.Add(r.Query);
            return Task.FromResult(Page(null));
        };

        await RunAsync(stratumTarget: 2);

        Assert.Equal(["a query"], queries);
    }

    [Fact]
    public async Task Discovery_VanishedEnrolledChannel_StillFillsStratum()
    {
        var a = Format("a");
        var vanished = Enrolled(a.Id, "FIXTURE_UC2");
        vanished.Status = CohortStatus.Vanished;
        Seed(a, Enrolled(a.Id, "FIXTURE_UC1"), vanished);
        var queries = new List<string>();
        _source.OnSearch = r =>
        {
            queries.Add(r.Query);
            return Task.FromResult(Page(null));
        };

        await RunAsync(stratumTarget: 2);

        Assert.Empty(queries);
    }

    private sealed class FailFirstSave : SaveChangesInterceptor
    {
        private int _saves;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref _saves) == 1
                ? throw new InvalidOperationException("first save fails")
                : ValueTask.FromResult(result);
    }
}
