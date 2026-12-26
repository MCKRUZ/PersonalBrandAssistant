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
    /// A refusal writes nothing.
    /// </summary>
    Task<Result<Guid>> ReserveAsync(QuotaBucket bucket, string method, int units, DataSource source, CancellationToken ct);

    /// <summary>Records how the reserved call ended: Succeeded, Failed or QuotaExceeded.</summary>
    Task CompleteAsync(Guid ledgerEntryId, QuotaCallOutcome outcome, CancellationToken ct);
}
