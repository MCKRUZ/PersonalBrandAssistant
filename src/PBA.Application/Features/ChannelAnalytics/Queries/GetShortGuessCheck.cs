using MediatR;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.ChannelAnalytics.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.ChannelAnalytics.Queries;

/// <summary>
/// The Short-guess check (format predictor slice 8 plan, section 6), on request, through the owner's Analytics
/// connection. It lives here, not under FormatPredictor, because only this feature may hold the OAuth client
/// (FormatPredictorArchitectureTests); it reads only the connected channel ("channel==MINE") and stores nothing.
/// Calls: channels.list, the uploads list (1 unit a page, at most MaxUploadPages), one Analytics report and
/// videos.list for the reported videos' lengths (1 unit per 50).
/// </summary>
public static class GetShortGuessCheck
{
    public const string Unavailable = "YouTube didn't answer the Short-guess check. Try again later.";
    public const string NoUploadsList = "YouTube gave no uploads list for the connected channel.";
    public const string UnexpectedReport = "YouTube's report didn't have the video and content-type columns.";

    public sealed record Query : IRequest<Result<ShortGuessCheckDto>>;

    public sealed class Handler(IYouTubeApiClient youtube, IPlatformTokenProvider tokens, IFormatPredictorSettingsReader settings,
        ShortGuessCheckCache cache)
        : IRequestHandler<Query, Result<ShortGuessCheckDto>>
    {
        public async Task<Result<ShortGuessCheckDto>> Handle(Query request, CancellationToken ct)
        {
            await cache.Gate.WaitAsync(ct);
            try
            {
                return await CheckAsync(settings.Read(), ct);
            }
            finally
            {
                cache.Gate.Release();
            }
        }

        private async Task<Result<ShortGuessCheckDto>> CheckAsync(FormatPredictorSettingsView s, CancellationToken ct)
        {
            var to = DateOnly.FromDateTime(s.Now.UtcDateTime);
            try
            {
                var token = await tokens.GetFreshAccessTokenAsync(Platform.YouTube, CredentialPurpose.Analytics, ct);
                if (!token.IsSuccess)
                {
                    return Result<ShortGuessCheckDto>.Fail(token.Errors.FirstOrDefault() ?? "YouTube analytics is unavailable.");
                }

                var channel = await youtube.GetChannelAsync(token.Value!, ct);
                if (string.IsNullOrEmpty(channel.UploadsPlaylistId))
                {
                    return Result<ShortGuessCheckDto>.Fail(NoUploadsList);
                }

                if (cache.Last is { } last && last.UploadsPlaylistId == channel.UploadsPlaylistId
                    && s.Now - last.Check.ComputedAt < ShortGuessCheckCache.Fresh)
                {
                    return Result<ShortGuessCheckDto>.Success(last.Check);
                }

                // The report first: it is on the Analytics quota, so a bad one costs no uploads pages.
                var reported = await ReportAsync(to, token.Value!, ct);
                if (reported is null)
                {
                    return Result<ShortGuessCheckDto>.Fail(UnexpectedReport);
                }

                var (uploads, capped) = await UploadsAsync(channel.UploadsPlaylistId, token.Value!, ct);

                var lengths = await LengthsAsync(reported.Select(r => r.VideoId).Distinct(StringComparer.Ordinal).ToList(), token.Value!, ct);
                var check = ShortGuessTable.Build(new ShortGuessTable.Inputs(
                    uploads, capped, reported, lengths, s.Tracking.LikelyShortMaxSeconds, GetShortGuessCheckLimits.From, to, s.Now));
                cache.Last = (channel.UploadsPlaylistId, check);
                return Result<ShortGuessCheckDto>.Success(check);
            }
            // An HTTP timeout throws TaskCanceledException without the request being cancelled; only a real cancel escapes.
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return Result<ShortGuessCheckDto>.Fail(Unavailable);
            }
        }

        private async Task<(List<string> Ids, bool Capped)> UploadsAsync(string playlistId, string token, CancellationToken ct)
        {
            var ids = new List<string>();
            string? page = null;
            for (var pages = 0; pages < GetShortGuessCheckLimits.MaxUploadPages; pages++)
            {
                var result = await youtube.GetUploadsPageAsync(playlistId, page, token, ct);
                ids.AddRange(result.VideoIds);
                page = result.NextPageToken;
                if (page is null)
                {
                    return (ids, false);
                }
            }

            return (ids, true);
        }

        private async Task<List<(string VideoId, string ContentType)>?> ReportAsync(DateOnly to, string token, CancellationToken ct)
        {
            var report = await youtube.RunAnalyticsReportAsync(new YouTubeReportRequest("channel==MINE", "video,creatorContentType",
                ["views"], GetShortGuessCheckLimits.From, to, "-views", GetShortGuessCheckLimits.TopVideos), token, ct);
            var video = Column(report, "video");
            var type = Column(report, "creatorContentType");
            if (video < 0 || type < 0)
            {
                return null;
            }

            return [.. report.Rows.Where(r => r.Count > Math.Max(video, type)).Select(r => (r[video], r[type]))];
        }

        private static int Column(YouTubeReportResult report, string name) =>
            report.Columns.Select(c => c.Name).ToList().FindIndex(n => string.Equals(n, name, StringComparison.Ordinal));

        private async Task<Dictionary<string, int?>> LengthsAsync(IReadOnlyList<string> ids, string token, CancellationToken ct)
        {
            var lengths = new Dictionary<string, int?>(StringComparer.Ordinal);
            foreach (var chunk in ids.Chunk(50))
            {
                foreach (var v in await youtube.GetVideoLengthsAsync(chunk, token, ct))
                {
                    lengths[v.VideoId] = v.DurationSeconds;
                }
            }

            return lengths;
        }
    }
}
