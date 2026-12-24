using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Google.Apis.Util;
using Google.Apis.YouTube.v3;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using static PBA.Infrastructure.Tests.FormatPredictor.OwnChannelCheckSafety;

namespace PBA.Infrastructure.Tests.FormatPredictor;

internal sealed record OwnChannelCheckResult(
    string SummaryPath, IReadOnlyList<string> Surprises, IReadOnlyDictionary<string, int> CallsPerBucket);

/// <summary>
/// The own-channel live check's steps (plan slice 6, section 4.3), kept apart from the test that runs them so the
/// whole run is rehearsed offline against the fake handler. It reads only the owner's channel, his uploads and
/// made-up IDs, and stops before writing anything if an answer names another channel or a video not his. It writes
/// one summary of counts, yes/no answers and reason names, outside every repository: no titles, no IDs. A probe that
/// throws for any other reason is recorded and the rest carry on, so one odd answer doesn't cost the others. A
/// "surprise" is an answer that differs from what the collector's code assumes.
/// </summary>
internal sealed partial class OwnChannelCheckRunner(Func<string, YouTubeService> serviceFor, string key, string outputDirectory)
{
    /// <summary>Keeps the uploads walk, with the other calls, under the plan's 20 shared units.</summary>
    public const int MaxUploadPages = 8;

    public const int SharedUnitCeiling = 20;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly SortedDictionary<string, object?> _summary = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, int> _calls = new(StringComparer.Ordinal)
    {
        ["BatchGetStats"] = 0, ["Search"] = 0, ["Shared"] = 0, ["WrongKey"] = 0,
    };
    private readonly List<string> _surprises = [];

    public async Task<OwnChannelCheckResult> RunAsync(CancellationToken ct)
    {
        var path = SummaryPath(outputDirectory, DateTimeOffset.UtcNow);
        using var service = serviceFor(key);
        var client = new YouTubePublicChannelDataSource(service, NullLogger<YouTubePublicChannelDataSource>.Instance);

        var channel = await ChannelAsync(client, ct);
        var uploads = await UploadsAsync(client, channel, ct);
        var own = uploads.ToHashSet(StringComparer.Ordinal);
        var sample = uploads.Take(50).ToList();

        await ProbeAsync("1.search", () => SearchAsync(service, ct), ct);
        var stats = await ProbeAsync("1.batchGetStats", () => StatsAsync(client, sample, own, ct), [], ct);
        await ProbeAsync("5.durations", () => DurationsAsync(service, sample, own, stats, ct), ct);
        await ProbeAsync("1.videosList", () => DetailsAsync(client, sample, own, ct), ct);
        await MadeUpIdsAsync(service, sample[0], own, ct);
        await ProbeAsync("3.madeUpPlaylist", () => MadeUpPlaylistAsync(service, ct), ct);
        await ProbeAsync("8.wrongKey", () => WrongKeyAsync(ct), ct);

        _summary["7.callsPerBucket"] = _calls;
        _summary["surprises"] = _surprises;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(_summary, Indented), new UTF8Encoding(false), ct);
        return new OwnChannelCheckResult(path, _surprises, _calls);
    }

    // A failure here means nothing else can be asked about the owner's channel, so the whole check stops.
    private async Task<ChannelFacts> ChannelAsync(YouTubePublicChannelDataSource client, CancellationToken ct)
    {
        _calls["Shared"]++;
        var result = await client.GetChannelsAsync([PinnedChannelId], ct);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"channels.list for the owner's channel failed with {PublicChannelErrorCodes.CodeOf(result)}; nothing else ran.");
        }

        EnsureOwnChannel(result.Value!.Select(c => c.ChannelId), "channels.list");
        if (result.Value!.Count != 1 || result.Value[0].UploadsPlaylistId != PinnedUploadsPlaylistId)
        {
            throw new OwnChannelSafetyException("channels.list didn't answer with exactly the owner's channel and his uploads list.");
        }

        var channel = result.Value[0];
        _summary["key.headerAccepted"] = true;
        _summary["1.channels.mapped"] = true;
        _summary["4.channel.videoCount"] = channel.VideoCount;
        Subscribers(channel.Subscribers);
        return channel;
    }

    private void Subscribers(long? subscribers)
    {
        _summary["6.subscribers.hidden"] = subscribers is null;
        if (subscribers is not { } count)
        {
            return;
        }

        var digits = count.ToString(CultureInfo.InvariantCulture);
        var zeros = digits.Length - digits.TrimEnd('0').Length;
        _summary["6.subscribers.digits"] = digits.Length;
        _summary["6.subscribers.trailingZeros"] = zeros;
        _summary["6.subscribers.rounding"] = digits.Length <= 3 ? "inconclusive: three digits or fewer"
            : zeros >= digits.Length - 3 ? "consistent with three significant figures" : "more than three significant figures";
    }

    private async Task<IReadOnlyList<string>> UploadsAsync(YouTubePublicChannelDataSource client, ChannelFacts channel, CancellationToken ct)
    {
        var ids = new List<string>();
        string? token = null;
        string? failed = null;
        var pages = 0;
        do
        {
            _calls["Shared"]++;
            pages++;
            var page = await client.GetUploadsPageAsync(PinnedUploadsPlaylistId, token, ct);
            if (!page.IsSuccess)
            {
                failed = PublicChannelErrorCodes.CodeOf(page);
                break;
            }

            ids.AddRange(page.Value!.Items.Select(i => i.VideoId));
            token = page.Value.NextPageToken;
        }
        while (token is not null && pages < MaxUploadPages);

        var distinct = ids.Distinct(StringComparer.Ordinal).ToList();
        _summary["1.playlistItems.mapped"] = failed is null;
        _summary["1.playlistItems.code"] = failed;
        _summary["4.uploads.count"] = distinct.Count;
        _summary["4.uploads.capped"] = token is not null;
        _summary["4.uploads.matchesVideoCount"] = failed is null && token is null ? distinct.Count == channel.VideoCount : null;
        return distinct.Count > 0 ? distinct
            : throw new InvalidOperationException("The owner's uploads list gave no videos, so no video probe can run; nothing was written.");
    }

    // The production interface has no channel filter, so the search goes to the SDK with channelId set to his
    // channel, and the answer then goes through the client's own mapping.
    private async Task SearchAsync(YouTubeService service, CancellationToken ct)
    {
        var call = service.Search.List(new Repeatable<string>(["snippet"]));
        call.ChannelId = PinnedChannelId;
        call.Type = new Repeatable<string>(["video"]);
        call.Order = SearchResource.ListRequest.OrderEnum.Date;
        call.MaxResults = 50;
        _calls["Search"]++;
        var (response, error) = await SendAsync(call.ExecuteAsync, ct);
        if (error is not null)
        {
            RecordFailure("1.search", error, "search.list");
            _surprises.Add("search.list on the owner's channel failed");
            return;
        }

        EnsureOwnChannel((response!.Items ?? []).Select(i => i.Snippet?.ChannelId), "search.list");
        var (hits, skipped) = YouTubePublicMappings.SearchHits(response);
        _summary["1.search.hits"] = hits.Count;
        _summary["1.search.skipped"] = skipped;
    }

    private async Task<IReadOnlyList<VideoStats>> StatsAsync(
        YouTubePublicChannelDataSource client, IReadOnlyList<string> sample, IReadOnlySet<string> own, CancellationToken ct)
    {
        _calls["BatchGetStats"]++;
        var result = await client.GetVideoStatsAsync(sample, ct);
        _summary["1.batchGetStats.mapped"] = result.IsSuccess;
        if (!result.IsSuccess)
        {
            _summary["1.batchGetStats.code"] = PublicChannelErrorCodes.CodeOf(result);
            _surprises.Add("videos.batchGetStats on the owner's own videos failed");
            return [];
        }

        EnsureOwnVideos(result.Value!.Select(s => s.VideoId), own, "videos.batchGetStats");
        _summary["1.batchGetStats.asked"] = sample.Count;
        _summary["1.batchGetStats.returned"] = result.Value!.Count;
        _summary["1.batchGetStats.likesHidden"] = result.Value.Count(s => s.Likes is null);
        _summary["1.batchGetStats.commentsHidden"] = result.Value.Count(s => s.Comments is null);
        return result.Value;
    }

    private async Task DetailsAsync(
        YouTubePublicChannelDataSource client, IReadOnlyList<string> sample, IReadOnlySet<string> own, CancellationToken ct)
    {
        _calls["Shared"]++;
        var result = await client.GetVideoDetailsAsync(sample, ct);
        _summary["1.videosList.mapped"] = result.IsSuccess;
        if (!result.IsSuccess)
        {
            _summary["1.videosList.code"] = PublicChannelErrorCodes.CodeOf(result);
            _surprises.Add("videos.list on the owner's own videos failed");
            return;
        }

        EnsureOwnVideos(result.Value!.Select(d => d.VideoId), own, "videos.list");
        _summary["1.videosList.asked"] = sample.Count;
        _summary["1.videosList.returned"] = result.Value!.Count;
    }

    // videos.list gives an ISO 8601 duration (PT4M13S) in whole seconds; batchGetStats's is rounded up from a decimal.
    private async Task DurationsAsync(YouTubeService service, IReadOnlyList<string> sample, IReadOnlySet<string> own,
        IReadOnlyList<VideoStats> stats, CancellationToken ct)
    {
        var call = service.Videos.List(new Repeatable<string>(["contentDetails"]));
        call.Id = new Repeatable<string>(sample);
        call.MaxResults = 50;
        _calls["Shared"]++;
        var (response, error) = await SendAsync(call.ExecuteAsync, ct);
        if (error is not null)
        {
            RecordFailure("5.durations", error, "videos.list");
            _surprises.Add("videos.list contentDetails on the owner's own videos failed");
            return;
        }

        var items = response!.Items ?? [];
        EnsureOwnVideos(items.Select(i => i.Id), own, "videos.list");
        var batch = stats.ToDictionary(s => s.VideoId, s => s.DurationSeconds, StringComparer.Ordinal);
        int compared = 0, exact = 0, unparsable = 0, largest = 0;
        foreach (var item in items.Where(i => batch.ContainsKey(i.Id)))
        {
            if (IsoSeconds(item.ContentDetails?.Duration) is not { } listed)
            {
                unparsable++;
                continue;
            }

            var difference = Math.Abs(batch[item.Id] - listed);
            (compared, exact, largest) = (compared + 1, exact + (difference == 0 ? 1 : 0), Math.Max(largest, difference));
        }

        _summary["5.durations.compared"] = compared;
        _summary["5.durations.exactMatches"] = exact;
        _summary["5.durations.largestDifferenceSeconds"] = largest;
        _summary["5.durations.unparsable"] = unparsable;
        JudgeDurations(compared, unparsable, largest, stats.Count);
    }

    // A one-second difference is the record's rounding up of a fraction, and the summary's counts show it for the
    // rounding decision. More than that means the two methods measure differently.
    private void JudgeDurations(int compared, int unparsable, int largest, int statsReturned)
    {
        if (largest > 1)
        {
            _surprises.Add("batchGetStats and videos.list disagree on durations by more than the rounding up");
        }

        if (unparsable > 0)
        {
            _surprises.Add("videos.list gave a duration the check could not parse");
        }

        if (compared == 0 && statsReturned > 0)
        {
            _surprises.Add("no duration could be compared");
        }
    }

    private static int? IsoSeconds(string? text)
    {
        try
        {
            return string.IsNullOrEmpty(text) ? null : (int)Math.Ceiling(XmlConvert.ToTimeSpan(text).TotalSeconds);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return null;
        }
    }
}
