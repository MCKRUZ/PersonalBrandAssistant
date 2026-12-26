using System.Collections.ObjectModel;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// A seeded, deterministic generator of obviously fake <c>FIXTURE_</c> channels: the only data any test
/// or pre-approval run sees. Each video holds a final view count and a growth curve; the fixture source
/// reports views only through <c>GetVideoStatsAsync</c>, and the view-blindness test varies them to prove
/// discovery and enrolment never depend on them. Time-dependent facts (whether a channel exists, which
/// uploads are public, current views) are not stored: the fixture source derives them from its clock.
/// Subscribers are reported exactly as configured, without the live API's rounding.
/// </summary>
public sealed class SyntheticWorld
{
    public const string FixturePrefix = "FIXTURE_";

    private readonly IReadOnlyDictionary<string, SyntheticChannel> _byChannelId;
    private readonly IReadOnlyDictionary<string, SyntheticChannel> _byPlaylistId;
    private readonly IReadOnlyDictionary<string, (SyntheticChannel Channel, SyntheticVideo Video)> _byVideoId;

    private SyntheticWorld(IReadOnlyList<SyntheticChannel> channels, int seed, IReadOnlyList<PlantedChannel>? planted = null)
    {
        Seed = seed;
        Planted = planted ?? [];
        Channels = channels;
        _byChannelId = channels.ToDictionary(c => c.ChannelId, StringComparer.Ordinal);
        _byPlaylistId = channels.ToDictionary(c => c.UploadsPlaylistId, StringComparer.Ordinal);
        _byVideoId = channels.SelectMany(c => c.Uploads.Select(v => (Channel: c, Video: v)))
            .ToDictionary(p => p.Video.VideoId, StringComparer.Ordinal);
    }

    /// <summary>Logged by tests so a failure can be reproduced.</summary>
    public int Seed { get; }

    /// <summary>In a stable order: generation order, or the order given to <see cref="FromChannels"/>.</summary>
    public IReadOnlyList<SyntheticChannel> Channels { get; }

    /// <summary>The planted truth, one per channel in channel order; empty unless the spec planted results.</summary>
    public IReadOnlyList<PlantedChannel> Planted { get; }

    /// <summary>Window videos of channels planted missing: a fixture source withholds their stats.</summary>
    public IReadOnlySet<string> PlantedMissingVideoIds() =>
        Planted.Where(p => p.Missing).SelectMany(p => p.WindowVideoIds).ToHashSet(StringComparer.Ordinal);

    public static SyntheticWorld Generate(SyntheticWorldSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Queries.Count == 0)
        {
            throw new ArgumentException("A synthetic world needs at least one query.", nameof(spec));
        }

        if (spec.Planted is not null)
        {
            return GeneratePlanted(spec);
        }

        // Views draw from their own stream, so changing them never shifts any other trait.
        var traits = new Random(spec.Seed);
        var views = new Random(unchecked(spec.Seed * 31 + 7));

        // New slice 3 traits: own stream, so slice 2 draws never move.
        var extras = new Random(unchecked(spec.Seed * 53 + 19));
        var channels = Enumerable.Range(0, spec.ChannelCount)
            .Select(i => SyntheticChannelGenerator.Generate(spec, i, traits, views, extras))
            .ToList();
        return FromChannels(channels, spec.Seed);
    }

    private static SyntheticWorld GeneratePlanted(SyntheticWorldSpec spec)
    {
        if (spec.ExtraQueryProbability != 0 || spec.Planted!.SuccessRates.Count != spec.Queries.Count)
        {
            throw new ArgumentException("A planted world needs one rate per query and no extra queries.", nameof(spec));
        }

        var traits = new Random(spec.Seed);
        var views = new Random(unchecked(spec.Seed * 31 + 7));
        var extras = new Random(unchecked(spec.Seed * 53 + 19));
        var planted = new Random(unchecked(spec.Seed * 71 + 29));
        var drawn = Enumerable.Range(0, spec.ChannelCount)
            .Select(i => PlantedChannelGenerator.Generate(spec, i, traits, views, extras, planted))
            .ToList();
        var world = FromChannels(drawn.Select(d => d.Channel), spec.Seed);
        return new SyntheticWorld(world.Channels, spec.Seed, [.. drawn.Select(d => d.Truth)]);
    }

    /// <summary>Builds a world from hand-made channels. Every ID must carry the prefix and be unique.</summary>
    public static SyntheticWorld FromChannels(IEnumerable<SyntheticChannel> channels, int seed = 0)
    {
        ArgumentNullException.ThrowIfNull(channels);
        var frozen = channels
            .Select(c => c with
            {
                Queries = Array.AsReadOnly(c.Queries.ToArray()),
                Uploads = Array.AsReadOnly(c.Uploads.ToArray()),
            })
            .ToList();
        Validate(frozen);
        return new SyntheticWorld(new ReadOnlyCollection<SyntheticChannel>(frozen), seed);
    }

    /// <summary>
    /// Twin world for the view-blindness test: everything identical except each video's Views, multiplied
    /// by a factor in [0, 1000] drawn from Random(viewSeed), with roughly zeroFraction of videos set to 0.
    /// Only the final count is scaled; the growth curve's shape is kept.
    /// </summary>
    public SyntheticWorld WithScaledViews(int viewSeed, double zeroFraction)
    {
        var random = new Random(viewSeed);
        var channels = new List<SyntheticChannel>(Channels.Count);
        foreach (var channel in Channels)
        {
            var uploads = new SyntheticVideo[channel.Uploads.Count];
            for (var i = 0; i < uploads.Length; i++)
            {
                var video = channel.Uploads[i];
                var zero = random.NextDouble() < zeroFraction;
                var factor = random.NextDouble() * 1000;
                uploads[i] = video with { Views = zero ? 0 : (long)Math.Round(video.Views * factor) };
            }

            channels.Add(channel with { Uploads = Array.AsReadOnly(uploads) });
        }

        return new SyntheticWorld(new ReadOnlyCollection<SyntheticChannel>(channels), Seed, Planted);
    }

    /// <summary>
    /// This world plus hand-made channels, such as the owner's own (slice 8), keeping the planted truth; the added
    /// channels have none. Every ID must still carry the prefix and be unique.
    /// </summary>
    public SyntheticWorld WithChannels(IEnumerable<SyntheticChannel> added)
    {
        var all = Channels.Concat(FromChannels(added).Channels).ToList();
        Validate(all);
        return new SyntheticWorld(new ReadOnlyCollection<SyntheticChannel>(all), Seed, Planted);
    }

    public SyntheticChannel? FindChannel(string channelId) => _byChannelId.GetValueOrDefault(channelId);

    public SyntheticChannel? FindByUploadsPlaylist(string uploadsPlaylistId) =>
        _byPlaylistId.GetValueOrDefault(uploadsPlaylistId);

    public (SyntheticChannel Channel, SyntheticVideo Video)? FindVideo(string videoId) =>
        _byVideoId.TryGetValue(videoId, out var found) ? found : null;

    private static void Validate(IReadOnlyList<SyntheticChannel> channels)
    {
        var channelIds = new HashSet<string>(StringComparer.Ordinal);
        var playlistIds = new HashSet<string>(StringComparer.Ordinal);
        var videoIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in channels)
        {
            Require(channel.ChannelId, channelIds, "channel");
            Require(channel.UploadsPlaylistId, playlistIds, "uploads playlist");
            foreach (var video in channel.Uploads)
            {
                Require(video.VideoId, videoIds, "video");
                RequireValidTraits(video);
            }
        }
    }

    private static void RequireValidTraits(SyntheticVideo video)
    {
        if (video.GrowthTauDays <= 0)
        {
            throw new ArgumentException($"Synthetic video '{video.VideoId}' needs a positive GrowthTauDays.");
        }

        if (video.DurationSeconds < 0)
        {
            throw new ArgumentException($"Synthetic video '{video.VideoId}' has a negative DurationSeconds.");
        }

        if (video.VanishedAt <= video.PublishedAt)
        {
            throw new ArgumentException($"Synthetic video '{video.VideoId}' must vanish after it is published.");
        }
    }

    private static void Require(string id, HashSet<string> seen, string kind)
    {
        if (!id.StartsWith(FixturePrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Synthetic {kind} id '{id}' must start with {FixturePrefix}.");
        }

        if (!seen.Add(id))
        {
            throw new ArgumentException($"Synthetic {kind} id '{id}' is not unique.");
        }
    }
}
