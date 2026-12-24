using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.OwnChannelCheckSafety;
using World = PBA.Infrastructure.Tests.FormatPredictor.OwnChannelRehearsalYouTube;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The own-channel check can run against Google only once its key is set, so the whole run is rehearsed here against
// a fake YouTube: it keeps to his channel, sends the key only in the header, stays under the plan's budget, writes
// no title and no ID, and stops before writing when an answer names a stranger.
public sealed class OwnChannelCheckRehearsalTests : IDisposable
{
    private readonly string _out = Path.Combine(Path.GetTempPath(), "pba-own-check-rehearsal-" + Guid.NewGuid().ToString("N"));

    public OwnChannelCheckRehearsalTests() => Directory.CreateDirectory(_out);

    public void Dispose() => Directory.Delete(_out, recursive: true);

    private async Task<(OwnChannelCheckResult Result, FakeYouTubeHandler Http)> RunAsync(World world)
    {
        var http = world.Handler();
        var runner = new OwnChannelCheckRunner(
            k => YouTubePublicChannelDataSource.CreateService(k, new FakeYouTubeHttpFactory(http), TimeSpan.FromSeconds(5)),
            World.RealKey, _out);
        return (await runner.RunAsync(CancellationToken.None), http);
    }

    [Fact]
    public async Task Run_AnswersEveryQuestion_WithinBudget_AndStoresNoTitleKeyOrId()
    {
        var (result, http) = await RunAsync(new World());

        Assert.Empty(result.Surprises);
        Assert.True(result.CallsPerBucket["Shared"] < OwnChannelCheckRunner.SharedUnitCeiling);
        Assert.Equal((4, 1, 1), (result.CallsPerBucket["BatchGetStats"], result.CallsPerBucket["Search"], result.CallsPerBucket["WrongKey"]));
        var summary = await File.ReadAllTextAsync(result.SummaryPath);
        Assert.Equal(_out, Path.GetDirectoryName(result.SummaryPath));
        foreach (var banned in new[] { World.Title, World.RealKey, LiveClientHarness.Key, PinnedChannelId, "FIXTURE_V0" })
        {
            Assert.DoesNotContain(banned, summary, StringComparison.Ordinal);
        }

        Assert.Contains("\"4.uploads.matchesVideoCount\": true", summary, StringComparison.Ordinal);
        Assert.Contains("\"5.durations.largestDifferenceSeconds\": 1", summary, StringComparison.Ordinal);
        Assert.Contains("\"8.wrongKey.saysKeyInvalid\": true", summary, StringComparison.Ordinal);
        Assert.Contains("\"3.madeUpPlaylist.mappedCode\": \"NotFound\"", summary, StringComparison.Ordinal);
        Assert.All(http.Requests, uri =>
        {
            Assert.DoesNotContain(World.RealKey, uri.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("key=", uri.Query, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(http.KeyHeaders, k => Assert.True(k is World.RealKey or LiveClientHarness.Key));
    }

    [Fact]
    public async Task Run_AsksOnlyAboutHisChannel_HisVideos_AndMadeUpIds()
    {
        var (_, http) = await RunAsync(new World());

        var own = World.OwnVideos.ToHashSet(StringComparer.Ordinal);
        foreach (var uri in http.Requests)
        {
            var query = Query(uri);
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (path.EndsWith("/search", StringComparison.Ordinal))
            {
                Assert.Equal(PinnedChannelId, Assert.Single(query["channelId"]));
            }

            foreach (var id in query.GetValueOrDefault("id") ?? [])
            {
                Assert.True(id == PinnedChannelId || own.Contains(id) || id == MalformedVideoId || IsUnusedShape(id),
                    $"The check asked about an ID outside his channel: {id}");
            }

            foreach (var playlist in query.GetValueOrDefault("playlistId") ?? [])
            {
                Assert.True(playlist == PinnedUploadsPlaylistId || (playlist.StartsWith("UU", StringComparison.Ordinal) && playlist.Length == 24));
            }
        }

        Assert.Single(http.Requests, u => Uri.UnescapeDataString(u.AbsolutePath).EndsWith("/search", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("search names another channel")]
    [InlineData("an unused ID answers with a video")]
    [InlineData("channels.list answers with another channel")]
    public async Task Run_AnswerNamingAStranger_StopsBeforeWritingAnything(string answer)
    {
        var world = answer switch
        {
            "search names another channel" => new World { StrangerInSearch = true },
            "an unused ID answers with a video" => new World { UnusedIdAnswersAStrangersVideo = true },
            _ => new World { ChannelAnswered = World.Stranger },
        };

        await Assert.ThrowsAsync<OwnChannelSafetyException>(() => RunAsync(world));

        Assert.Empty(Directory.EnumerateFileSystemEntries(_out));
    }

    [Fact]
    public async Task Run_WrongKeyNotMisconfigured_IsASurprise()
    {
        var (result, _) = await RunAsync(new World { WrongKeyStatus = 403, WrongKeyReason = "forbidden", WrongKeyDetailReason = null });

        Assert.Equal(["a wrong key did not map to Misconfigured"], result.Surprises);
    }

    // Each of these answers breaks something the collector assumes, so the check must say so and still finish.
    [Theory]
    [InlineData("durations disagree", "batchGetStats and videos.list disagree on durations by more than the rounding up")]
    [InlineData("a duration won't parse", "videos.list gave a duration the check could not parse")]
    [InlineData("the durations call fails", "videos.list contentDetails on the owner's own videos failed")]
    [InlineData("the durations answer is empty", "no duration could be compared")]
    [InlineData("the durations call times out", "5.durations threw TaskCanceledException")]
    [InlineData("unused IDs fail", "2.batchGetStats.unusedOnly answered 0 item(s) with ")]
    public async Task Run_AnswerBreakingAnAssumption_IsASurpriseAndTheRunFinishes(string answer, string surprise)
    {
        var world = answer switch
        {
            "durations disagree" => new World { ListedDuration = "PT1M9S" },
            "a duration won't parse" => new World { ListedDuration = "about a minute" },
            "the durations call fails" => new World { DurationsFail = true },
            "the durations call times out" => new World { DurationsTimeOut = true },
            "the durations answer is empty" => new World { DurationsEmpty = true },
            _ => new World { UnusedIdsFail = true },
        };

        var (result, _) = await RunAsync(world);

        Assert.Contains(result.Surprises, s => s.StartsWith(surprise, StringComparison.Ordinal));
        Assert.True(File.Exists(result.SummaryPath));
    }

    // Google can echo what it was sent, so a reason that isn't letters and underscores is withheld, not stored.
    [Fact]
    public async Task Run_ReasonThatIsntAName_IsWithheld()
    {
        const string echoed = "AIzaFIXTURE0echoed0key0value";
        var (result, _) = await RunAsync(new World { WrongKeyReason = echoed });

        var summary = await File.ReadAllTextAsync(result.SummaryPath);
        Assert.DoesNotContain(echoed, summary, StringComparison.Ordinal);
        Assert.Contains("\"withheld\"", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void SummaryPath_InsideThisRepository_IsRefused()
    {
        var insideRepo = Path.GetDirectoryName(typeof(OwnChannelCheckRehearsalTests).Assembly.Location)!;

        Assert.Throws<OwnChannelSafetyException>(() => SummaryPath(insideRepo, DateTimeOffset.UtcNow));
        Assert.StartsWith(_out, SummaryPath(_out, DateTimeOffset.UtcNow), StringComparison.Ordinal);
    }

    // Each marker on its own, in a folder outside any real repository: .git as a folder, .git as a file (a
    // worktree, like this one) and PBA.slnx.
    [Theory]
    [InlineData(".git", true)]
    [InlineData(".git", false)]
    [InlineData("PBA.slnx", false)]
    public void SummaryPath_UnderAnyRepositoryMarker_IsRefused(string marker, bool isFolder)
    {
        var repo = Directory.CreateDirectory(Path.Combine(_out, "repo")).FullName;
        if (isFolder)
        {
            Directory.CreateDirectory(Path.Combine(repo, marker));
        }
        else
        {
            File.WriteAllText(Path.Combine(repo, marker), "");
        }

        var deep = Directory.CreateDirectory(Path.Combine(repo, "bin", "out")).FullName;

        Assert.Throws<OwnChannelSafetyException>(() => SummaryPath(deep, DateTimeOffset.UtcNow));
        Assert.Throws<OwnChannelSafetyException>(() => SummaryPath(repo, DateTimeOffset.UtcNow));
    }

    // A channel with hundreds of uploads would otherwise walk past the plan's 20 shared units.
    [Fact]
    public async Task Run_EndlessUploads_StopsAtTheCap_AndSaysSo()
    {
        var (result, _) = await RunAsync(new World { EndlessUploads = true });

        Assert.True(result.CallsPerBucket["Shared"] < OwnChannelCheckRunner.SharedUnitCeiling);
        var summary = await File.ReadAllTextAsync(result.SummaryPath);
        Assert.Contains("\"4.uploads.capped\": true", summary, StringComparison.Ordinal);
        Assert.Contains("\"4.uploads.matchesVideoCount\": null", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void RandomIds_AreWellFormed()
    {
        for (var i = 0; i < 200; i++)
        {
            Assert.True(IsUnusedShape(RandomUnusedVideoId()));
            var playlist = RandomUnusedPlaylistId();
            Assert.True(playlist.Length == 24 && playlist.StartsWith("UU", StringComparison.Ordinal) && "AQgw".Contains(playlist[^1]));
        }

        Assert.Contains('!', MalformedVideoId);
    }

    private static bool IsUnusedShape(string id) =>
        id.Length == 11 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && VideoIdLastCharacters.Contains(id[^1]);

    private static Dictionary<string, List<string>> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]))
            .ToDictionary(g => g.Key, g => g.SelectMany(p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : "").Split(',')).ToList());
}
