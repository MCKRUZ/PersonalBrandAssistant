using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using Codes = PBA.Application.Common.Interfaces.PublicChannelErrorCodes;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// One video method call, with one retry and a split on repeated failure, so a single bad ID can't hide the
// rest of its batch. Results are keyed by ID; a not-found answer omits every ID; a failure is never a miss.
public class SplittingBatchCallerTests
{
    private sealed record Item(string Id);

    private static readonly string[] Eight = [.. Enumerable.Range(0, 8).Select(i => $"FIXTURE_v{i}")];

    private sealed class FakeCall(Func<IReadOnlyList<string>, int, Result<IReadOnlyList<Item>>> answer)
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<Result<IReadOnlyList<Item>>> InvokeAsync(IReadOnlyList<string> ids, CancellationToken ct)
        {
            Calls.Add(ids);
            return Task.FromResult(answer(ids, Calls.Count));
        }

        public IEnumerable<int> Sizes => Calls.Select(c => c.Count);
    }

    private static Result<IReadOnlyList<Item>> Answer(IEnumerable<string> ids) =>
        Result<IReadOnlyList<Item>>.Success([.. ids.Select(id => new Item(id))]);

    private static Result<IReadOnlyList<Item>> Fail(string code) => Codes.Failure<IReadOnlyList<Item>>(code);

    private static Task<VideoBatchOutcome<Item>> RunAsync(IReadOnlyList<string> ids, FakeCall call) =>
        SplittingBatchCaller.CallAsync<Item>(ids, call.InvokeAsync, i => i.Id, NullLogger.Instance, default);

    [Fact]
    public async Task CallAsync_ReversedAnswer_KeyedById()
    {
        var call = new FakeCall((ids, _) => Answer(ids.Reverse()));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal(Eight.Order(StringComparer.Ordinal), outcome.Returned.Keys.Order(StringComparer.Ordinal));
        Assert.All(outcome.Returned, kv => Assert.Equal(kv.Key, kv.Value.Id));
        Assert.Empty(outcome.Omitted);
        Assert.Empty(outcome.Failed);
        Assert.Null(outcome.StopCode);
    }

    [Fact]
    public async Task CallAsync_IdsMissingFromAnswer_Omitted_UnrequestedIgnored()
    {
        var call = new FakeCall((ids, _) => Answer(ids.Skip(2).Append("FIXTURE_unrequested").Append(ids[^1])));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal(Eight[..2], outcome.Omitted);
        Assert.Equal(6, outcome.Returned.Count);
        Assert.DoesNotContain("FIXTURE_unrequested", outcome.Returned.Keys);
        Assert.Single(call.Calls);
    }

    [Fact]
    public async Task CallAsync_NotFound_EveryIdOmitted_NoRetry()
    {
        var call = new FakeCall((_, _) => Fail(Codes.NotFound));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal(Eight, outcome.Omitted);
        Assert.Empty(outcome.Returned);
        Assert.Empty(outcome.Failed);
        Assert.Single(call.Calls);
    }

    [Fact]
    public async Task CallAsync_BadIdFirst_SplitsDepthFirst_BadIdIsolated()
    {
        var call = new FakeCall((ids, _) => ids.Contains(Eight[0]) ? Fail(Codes.Upstream) : Answer(ids));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal([8, 8, 4, 4, 2, 2, 1, 1, 1, 2, 4], call.Sizes);
        Assert.Equal([Eight[0]], outcome.Failed);
        Assert.Equal(Eight[1..].Order(StringComparer.Ordinal), outcome.Returned.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(outcome.Omitted);
        Assert.Null(outcome.StopCode);
    }

    [Fact]
    public async Task CallAsync_FailsOnceThenAnswers_RetriedWithoutSplit()
    {
        var call = new FakeCall((ids, n) => n == 1 ? Fail(Codes.Upstream) : Answer(ids));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal([8, 8], call.Sizes);
        Assert.Equal(8, outcome.Returned.Count);
    }

    [Fact]
    public async Task CallAsync_ThrownException_CountsAsUpstream_Retried()
    {
        var calls = 0;
        Task<Result<IReadOnlyList<Item>>> Throwing(IReadOnlyList<string> ids, CancellationToken ct) =>
            ++calls == 1 ? throw new HttpRequestException("boom") : Task.FromResult(Answer(ids));

        var outcome = await SplittingBatchCaller.CallAsync<Item>(Eight, Throwing, i => i.Id, NullLogger.Instance, default);

        Assert.Equal(2, calls);
        Assert.Equal(8, outcome.Returned.Count);
        Assert.Empty(outcome.Failed);
    }

    [Fact]
    public async Task CallAsync_Cancellation_Propagates()
    {
        static Task<Result<IReadOnlyList<Item>>> Cancelled(IReadOnlyList<string> ids, CancellationToken ct) =>
            throw new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SplittingBatchCaller.CallAsync<Item>(Eight, Cancelled, i => i.Id, NullLogger.Instance, default));
    }

    [Fact]
    public async Task CallAsync_MoreThan50Ids_AtMost50PerCall()
    {
        var ids = Enumerable.Range(0, 120).Select(i => $"FIXTURE_v{i:D3}").ToArray();
        var call = new FakeCall((batch, _) => Answer(batch));

        var outcome = await RunAsync(ids, call);

        Assert.Equal([50, 50, 20], call.Sizes);
        Assert.Equal(120, outcome.Returned.Count);
    }

    [Fact]
    public async Task CallAsync_StopCode_EndsRemainingCalls_UnansweredFailed()
    {
        var ids = Enumerable.Range(0, 120).Select(i => $"FIXTURE_v{i:D3}").ToArray();
        var call = new FakeCall((batch, n) => n == 1 ? Answer(batch) : Fail(Codes.QuotaExceeded));

        var outcome = await RunAsync(ids, call);

        Assert.Equal([50, 50], call.Sizes);
        Assert.Equal(Codes.QuotaExceeded, outcome.StopCode);
        Assert.Equal(50, outcome.Returned.Count);
        Assert.Equal(ids[50..], outcome.Failed);
        Assert.Empty(outcome.Omitted);
    }

    [Fact]
    public async Task CallAsync_StopOnRetry_EveryIdFailed()
    {
        var call = new FakeCall((_, n) => Fail(n == 1 ? Codes.Upstream : Codes.RateLimited));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal([8, 8], call.Sizes);
        Assert.Equal(Codes.RateLimited, outcome.StopCode);
        Assert.Equal(Eight, outcome.Failed);
    }

    [Fact]
    public async Task CallAsync_StopInFirstHalf_SecondHalfNeverCalled_AllFailed()
    {
        var call = new FakeCall((_, n) => Fail(n <= 2 ? Codes.Upstream : Codes.QuotaRefused));

        var outcome = await RunAsync(Eight, call);

        Assert.Equal([8, 8, 4], call.Sizes);
        Assert.Equal(Codes.QuotaRefused, outcome.StopCode);
        Assert.Equal(Eight, outcome.Failed);
        Assert.Empty(outcome.Returned);
    }

    [Theory]
    [InlineData(PublicChannelErrorCodes.QuotaRefused, true)]
    [InlineData(PublicChannelErrorCodes.QuotaExceeded, true)]
    [InlineData(PublicChannelErrorCodes.RateLimited, true)]
    [InlineData(PublicChannelErrorCodes.NotApproved, true)]
    [InlineData(PublicChannelErrorCodes.Upstream, false)]
    [InlineData(PublicChannelErrorCodes.NotFound, false)]
    [InlineData(PublicChannelErrorCodes.RetentionUnhealthy, false)]
    [InlineData(null, false)]
    public void IsStop_OnlyQuotaRateAndApprovalRefusals(string? code, bool expected) =>
        Assert.Equal(expected, SplittingBatchCaller.IsStop(code));
}
