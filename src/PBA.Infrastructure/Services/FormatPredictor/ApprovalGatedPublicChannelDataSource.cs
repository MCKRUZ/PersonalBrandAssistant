using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Wraps live sources only (slice 6). Refuses every data call with NotApproved, without calling the inner
/// source, unless the feature is enabled, derived metrics are approved and an approval reference is recorded.
/// Settings are read on every call; in prod they come from compose environment variables that do not
/// reload, so a restart is the real switch.
/// </summary>
public sealed class ApprovalGatedPublicChannelDataSource(
    IPublicChannelDataSource inner,
    IOptionsMonitor<FormatPredictorOptions> options) : IPublicChannelDataSource
{
    internal IPublicChannelDataSource Inner => inner;

    /// <summary>Metadata about the wrapped source, not a data call.</summary>
    public DataSource Source => inner.Source;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct) =>
        Refusal<SearchPage>() ?? inner.SearchVideosAsync(request, ct);

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Refusal<IReadOnlyList<ChannelFacts>>() ?? inner.GetChannelsAsync(ids, ct);

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct) =>
        Refusal<UploadsPage>() ?? inner.GetUploadsPageAsync(uploadsPlaylistId, pageToken, ct);

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Refusal<IReadOnlyList<VideoStats>>() ?? inner.GetVideoStatsAsync(ids, ct);

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Refusal<IReadOnlyList<VideoDetails>>() ?? inner.GetVideoDetailsAsync(ids, ct);

    // Checked before any argument is used, so a refused call never depends on its arguments.
    private Task<Result<T>>? Refusal<T>()
    {
        var o = options.CurrentValue;
        var reason = !o.Enabled ? "feature disabled (FormatPredictor:Enabled is false)"
            : !o.DerivedMetricsApproved ? "not approved (FormatPredictor:DerivedMetricsApproved is false)"
            : string.IsNullOrWhiteSpace(o.ApprovalReference) ? "no approval reference (FormatPredictor:ApprovalReference)"
            : null;
        return reason is null
            ? null
            : Task.FromResult(PublicChannelErrorCodes.Failure<T>(PublicChannelErrorCodes.NotApproved, reason));
    }
}
