using System.Text.RegularExpressions;
using Google;
using Google.Apis.Util;
using Google.Apis.YouTube.v3;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using static PBA.Infrastructure.Tests.FormatPredictor.OwnChannelCheckSafety;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The error probes go to the SDK directly, not through the client, because the client reduces an unknown reason to
// "other" and those reasons are what the probes are for. Each records Google's status and reason names, then the
// code the client's own mapping gives the same answer.
internal sealed partial class OwnChannelCheckRunner
{
    private async Task MadeUpIdsAsync(YouTubeService service, string ownId, IReadOnlySet<string> own, CancellationToken ct)
    {
        // Mixed with one of his own, as the splitter sees them, and alone. The collector never sends a malformed ID
        // (every ID it holds came from the API), so that case is recorded but expects nothing.
        var cases = new (string Name, string[] Ids, int? Expected)[]
        {
            ("ownPlusMalformed", [ownId, MalformedVideoId], null),
            ("ownPlusUnused", [ownId, RandomUnusedVideoId()], 1),
            ("unusedOnly", [RandomUnusedVideoId(), RandomUnusedVideoId()], 0),
        };
        foreach (var (name, ids, expected) in cases)
        {
            var stats = $"2.batchGetStats.{name}";
            var list = $"2.videosList.{name}";
            await ProbeAsync(stats, () => StatsProbeAsync(service, stats, ids, own, expected, ct), ct);
            await ProbeAsync(list, () => ListProbeAsync(service, list, ids, own, expected, ct), ct);
        }
    }

    // The collector reads an ID missing from an answer as a vanished video. Any other answer to a well-formed unused
    // ID would leave a deleted video counted as a failed read forever.
    private void CheckOmission(string prefix, int? expected, int returned, string code)
    {
        if (expected is not { } want
            || (returned == want && (code == "ok" || (want == 0 && code == PublicChannelErrorCodes.NotFound))))
        {
            return;
        }

        _surprises.Add($"{prefix} answered {returned} item(s) with {code}, expected {want} and an omission");
    }

    private async Task StatsProbeAsync(YouTubeService service, string prefix, string[] ids, IReadOnlySet<string> own,
        int? expected, CancellationToken ct)
    {
        var call = service.Videos.BatchGetStats();
        call.Id = new Repeatable<string>(ids);
        call.Part = new Repeatable<string>(["id", "snippet", "statistics", "contentDetails"]);
        _calls["BatchGetStats"]++;
        var (response, error) = await SendAsync(call.ExecuteAsync, ct);
        if (error is not null)
        {
            CheckOmission(prefix, expected, 0, RecordFailure(prefix, error, "videos.batchGetStats"));
            return;
        }

        var items = response!.Items ?? [];
        EnsureOwnVideos(items.Select(i => i.Id), own, "videos.batchGetStats");
        var mapped = YouTubePublicMappings.Stats(response);
        var code = mapped.IsSuccess ? "ok" : PublicChannelErrorCodes.CodeOf(mapped) ?? PublicChannelErrorCodes.Upstream;
        _summary[$"{prefix}.returned"] = items.Count;
        _summary[$"{prefix}.mappedCode"] = code;
        CheckOmission(prefix, expected, items.Count, code);
    }

    private async Task ListProbeAsync(YouTubeService service, string prefix, string[] ids, IReadOnlySet<string> own,
        int? expected, CancellationToken ct)
    {
        var call = service.Videos.List(new Repeatable<string>(["snippet", "status"]));
        call.Id = new Repeatable<string>(ids);
        call.MaxResults = 50;
        _calls["Shared"]++;
        var (response, error) = await SendAsync(call.ExecuteAsync, ct);
        if (error is not null)
        {
            CheckOmission(prefix, expected, 0, RecordFailure(prefix, error, "videos.list"));
            return;
        }

        var items = response!.Items ?? [];
        EnsureOwnVideos(items.Select(i => i.Id), own, "videos.list");
        EnsureOwnChannel(items.Select(i => i.Snippet?.ChannelId), "videos.list");
        var mapped = YouTubePublicMappings.Details(response);
        var code = mapped.IsSuccess ? "ok" : PublicChannelErrorCodes.CodeOf(mapped) ?? PublicChannelErrorCodes.Upstream;
        _summary[$"{prefix}.returned"] = items.Count;
        _summary[$"{prefix}.mappedCode"] = code;
        CheckOmission(prefix, expected, items.Count, code);
    }

    // Tracking reads a missing uploads list as a vanished channel, so anything but NotFound is a surprise.
    private async Task MadeUpPlaylistAsync(YouTubeService service, CancellationToken ct)
    {
        var call = service.PlaylistItems.List(new Repeatable<string>(["contentDetails"]));
        call.PlaylistId = RandomUnusedPlaylistId();
        call.MaxResults = 50;
        _calls["Shared"]++;
        var (response, error) = await SendAsync(call.ExecuteAsync, ct);
        if (error is null)
        {
            if ((response!.Items ?? []).Count > 0)
            {
                throw new OwnChannelSafetyException("A made-up playlist ID answered with items; the check stopped and wrote nothing.");
            }

            _summary["3.madeUpPlaylist.answer"] = "empty list";
            _surprises.Add("a made-up playlist ID answered with an empty list, not NotFound");
            return;
        }

        if (RecordFailure("3.madeUpPlaylist", error, "playlistItems.list") != PublicChannelErrorCodes.NotFound)
        {
            _surprises.Add("a made-up playlist ID did not map to NotFound");
        }
    }

    // A key Google can't match to a project spends no quota on his. Only a reason naming an invalid key shows that
    // Google read the header at all, rather than seeing a call with no key.
    private async Task WrongKeyAsync(CancellationToken ct)
    {
        using var wrong = serviceFor(LiveClientHarness.Key);
        var call = wrong.Channels.List(new Repeatable<string>(["id"]));
        call.Id = PinnedChannelId;
        _calls["WrongKey"]++;
        var (_, error) = await SendAsync(call.ExecuteAsync, ct);
        if (error is null)
        {
            _summary["8.wrongKey.accepted"] = true;
            _surprises.Add("a wrong key was accepted");
            return;
        }

        var code = RecordFailure("8.wrongKey", error, "channels.list");
        _summary["8.wrongKey.saysKeyInvalid"] = ReasonsOf(error).Any(r => r is "keyInvalid" or "API_KEY_INVALID");
        if (code != PublicChannelErrorCodes.Misconfigured)
        {
            _surprises.Add("a wrong key did not map to Misconfigured");
        }
    }

    private string RecordFailure(string prefix, GoogleApiException error, string method)
    {
        var (code, _) = YouTubeErrorMapping.FromGoogle(error, method);
        _summary[$"{prefix}.status"] = (int)error.HttpStatusCode;
        _summary[$"{prefix}.reasons"] = ReasonsOf(error).Select(r => ReasonName().IsMatch(r) ? r : "withheld").Distinct().ToList();
        _summary[$"{prefix}.mappedCode"] = code;
        return code;
    }

    private static IEnumerable<string> ReasonsOf(GoogleApiException error) =>
        (error.Error?.Errors ?? [])
            .Select(e => e?.Reason)
            .Where(r => !string.IsNullOrEmpty(r))
            .Select(r => r!)
            .Concat(YouTubeErrorMapping.DetailReasons(error.Error?.ErrorResponseContent));

    private static async Task<(T? Response, GoogleApiException? Error)> SendAsync<T>(
        Func<CancellationToken, Task<T>> execute, CancellationToken ct) where T : class
    {
        try
        {
            return (await execute(ct), null);
        }
        catch (GoogleApiException ex)
        {
            return (null, ex);
        }
    }

    private Task ProbeAsync(string probe, Func<Task> run, CancellationToken ct) =>
        ProbeAsync(probe, async () =>
        {
            await run();
            return true;
        }, false, ct);

    // A cancellation the caller asked for stops the run. One that it didn't (HttpClient's own timeout throws the
    // same exception type) is a finding about that call, so the rest of the check still runs.
    private async Task<T> ProbeAsync<T>(string probe, Func<Task<T>> run, T fallback, CancellationToken ct)
    {
        try
        {
            return await run();
        }
        catch (Exception ex) when (ex is not OwnChannelSafetyException
                                   && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            // The type only: a message can carry text Google wrote.
            _summary[$"{probe}.threw"] = ex.GetType().Name;
            _surprises.Add($"{probe} threw {ex.GetType().Name}");
            return fallback;
        }
    }

    // A reason name is letters and underscores. Anything else is withheld, so no text Google wrote (an echoed key
    // included) is stored.
    [GeneratedRegex("^[A-Za-z_]{1,64}$")]
    private static partial Regex ReasonName();
}
