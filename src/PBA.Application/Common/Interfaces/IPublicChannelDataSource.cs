using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Common.Interfaces;

/// <summary>
/// The only path to other channels' public YouTube data. Every live implementation must be wrapped
/// by the approval gate and the quota meter, and nothing in the Format Predictor may reach YouTube
/// any other way. Channel and upload records carry no view counts and no titles; <see cref="VideoStats"/>
/// carries views and <see cref="VideoDetails"/> carries titles, and only tracking and the sweep may call
/// the two methods that return them.
/// Failures carry a <see cref="PublicChannelErrorCodes"/> code in <c>Errors[0]</c>.
/// </summary>
public interface IPublicChannelDataSource
{
    DataSource Source { get; }

    /// <summary>Date-ordered video search. Costs one call in the Search bucket.</summary>
    Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct);

    /// <summary>At most 50 ids. Unknown or vanished ids are left out. One unit in the Shared bucket.</summary>
    Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct);

    /// <summary>One page of a channel's uploads, newest first. One unit in the Shared bucket.</summary>
    Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct);

    /// <summary>At most 50 ids. One call in the BatchGetStats bucket. Not atomic: any id may be left out with
    /// no error. A NotFound failure means every requested id was omitted, the same as an empty list.</summary>
    Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct);

    /// <summary>At most 50 ids. Omitted ids are left out. One unit in the Shared bucket. A NotFound failure
    /// means every requested id was omitted.</summary>
    Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct);
}
