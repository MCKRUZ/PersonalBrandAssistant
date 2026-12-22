using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The one call-with-retry-and-split helper for both video methods. IDs go at most 50 per call. A failed call
/// is retried once; a second failure splits the IDs in half and recurses, first half first, down to one ID,
/// which is then recorded failed, so one bad ID can't hide the rest of its batch. A not-found answer omits
/// every ID. A quota, rate or approval refusal ends every remaining call, and every unanswered ID is failed:
/// a failure is never a miss. A thrown exception other than cancellation counts as Upstream.
/// </summary>
internal static class SplittingBatchCaller
{
    public const int MaxIdsPerCall = 50;

    public static async Task<VideoBatchOutcome<T>> CallAsync<T>(
        IReadOnlyList<string> ids,
        Func<IReadOnlyList<string>, CancellationToken, Task<Result<IReadOnlyList<T>>>> call,
        Func<T, string> idOf,
        ILogger logger,
        CancellationToken ct)
    {
        var run = new Run<T>(call, idOf, logger);
        foreach (var chunk in ids.Chunk(MaxIdsPerCall))
        {
            await run.CallSplittingAsync(chunk, ct);
        }

        return new VideoBatchOutcome<T>(run.Returned, run.Omitted, run.Failed, run.StopCode);
    }

    internal static bool IsStop(string? code) => code is PublicChannelErrorCodes.QuotaRefused
        or PublicChannelErrorCodes.QuotaExceeded or PublicChannelErrorCodes.RateLimited or PublicChannelErrorCodes.NotApproved;

    private sealed class Run<T>(
        Func<IReadOnlyList<string>, CancellationToken, Task<Result<IReadOnlyList<T>>>> call,
        Func<T, string> idOf,
        ILogger logger)
    {
        public Dictionary<string, T> Returned { get; } = new(StringComparer.Ordinal);
        public List<string> Omitted { get; } = [];
        public List<string> Failed { get; } = [];
        public string? StopCode { get; private set; }

        public async Task CallSplittingAsync(IReadOnlyList<string> ids, CancellationToken ct)
        {
            if (StopCode is not null)
            {
                Failed.AddRange(ids);
                return;
            }

            var code = await TryCallAsync(ids, ct);
            if (code is not null && !IsStop(code))
            {
                code = await TryCallAsync(ids, ct);
            }

            if (code is null)
            {
                return;
            }

            var stop = IsStop(code);
            if (stop || ids.Count == 1)
            {
                StopCode = stop ? code : null;
                logger.LogWarning("Video call for {Count} IDs failed with {Code}; recording them failed", ids.Count, code);
                Failed.AddRange(ids);
                return;
            }

            var half = ids.Count / 2;
            await CallSplittingAsync([.. ids.Take(half)], ct);
            await CallSplittingAsync([.. ids.Skip(half)], ct);
        }

        // Null when the call was answered (success or not-found), else the failure code.
        private async Task<string?> TryCallAsync(IReadOnlyList<string> ids, CancellationToken ct)
        {
            Result<IReadOnlyList<T>> result;
            try
            {
                result = await call(ids, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Video call for {Count} IDs threw; counting it as {Code}", ids.Count, PublicChannelErrorCodes.Upstream);
                return PublicChannelErrorCodes.Upstream;
            }

            if (result.IsSuccess)
            {
                Answer(ids, result.Value!);
                return null;
            }

            var code = PublicChannelErrorCodes.CodeOf(result) ?? PublicChannelErrorCodes.Upstream;
            if (code != PublicChannelErrorCodes.NotFound)
            {
                return code;
            }

            Omitted.AddRange(ids);
            return null;
        }

        private void Answer(IReadOnlyList<string> ids, IReadOnlyList<T> items)
        {
            var requested = ids.ToHashSet(StringComparer.Ordinal);
            var answered = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                var id = idOf(item);
                if (requested.Contains(id))
                {
                    answered.TryAdd(id, item);
                }
            }

            foreach (var id in ids)
            {
                if (answered.TryGetValue(id, out var item))
                {
                    Returned.TryAdd(id, item);
                }
                else
                {
                    Omitted.Add(id);
                }
            }
        }
    }
}
