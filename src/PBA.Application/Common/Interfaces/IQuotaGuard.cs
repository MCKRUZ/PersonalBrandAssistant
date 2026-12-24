using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Common.Interfaces;

/// <summary>Reserves the Format Predictor's own YouTube quota in a persisted ledger.</summary>
public interface IQuotaGuard
{
    /// <summary>
    /// Reserves <paramref name="units"/> in <paramref name="bucket"/> for the current quota day and
    /// <paramref name="source"/>, committing a Reserved ledger row before returning its id.
    /// Fails with <see cref="PublicChannelErrorCodes.QuotaExceeded"/> when the bucket is closed for the day,
    /// or <see cref="PublicChannelErrorCodes.QuotaRefused"/> when used + units would pass the ceiling.
    /// A refusal writes nothing. <paramref name="step"/> names the collector step making the call, if any.
    /// </summary>
    Task<Result<Guid>> ReserveAsync(QuotaBucket bucket, string method, int units, DataSource source, CancellationToken ct,
        string? step = null);

    /// <summary>
    /// Records how the reserved call ended: Succeeded, Failed, QuotaExceeded or RateLimited. For a batch call,
    /// <paramref name="requested"/> is the distinct IDs asked for and <paramref name="returned"/> how many came back.
    /// </summary>
    Task CompleteAsync(Guid ledgerEntryId, QuotaCallOutcome outcome, CancellationToken ct, int? requested = null, int? returned = null);
}
