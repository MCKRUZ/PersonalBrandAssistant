using System.Collections.ObjectModel;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// A seeded, deterministic generator of obviously fake <c>FIXTURE_</c> channels: the only data any test
/// or pre-approval run sees. Views are held internally so the view-blindness test can vary them, even
/// though <c>IPublicChannelDataSource</c> never exposes them. Time-dependent facts (whether a channel
/// exists, which uploads are public) are not stored: the fixture source derives them from its clock.
/// Subscribers are reported exactly as configured, without the live API's rounding.
/// </summary>
public sealed class SyntheticWorld
{
    public const string FixturePrefix = "FIXTURE_";

    private readonly IReadOnlyDictionary<string, SyntheticChannel> _byChannelId;
    private readonly IReadOnlyDictionary<string, SyntheticChannel> _byPlaylistId;

    private SyntheticWorld(IReadOnlyList<SyntheticChannel> channels, int seed)
    {
        Seed = seed;
        Channels = channels;
        _byChannelId = channels.ToDictionary(c => c.ChannelId, StringComparer.Ordinal);
        _byPlaylistId = channels.ToDictionary(c => c.UploadsPlaylistId, StringComparer.Ordinal);
    }

    /// <summary>Logged by tests so a failure can be reproduced.</summary>
    public int Seed { get; }

    /// <summary>In a stable order: generation order, or the order given to <see cref="FromChannels"/>.</summary>
    public IReadOnlyList<SyntheticChannel> Channels { get; }

    public static SyntheticWorld Generate(SyntheticWorldSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Queries.Count == 0)
        {
            throw new ArgumentException("A synthetic world needs at least one query.", nameof(spec));
        }

        // Views draw from their own stream, so changing them never shifts any other trait.
        var traits = new Random(spec.Seed);
        var views = new Random(unchecked(spec.Seed * 31 + 7));
        var channels = Enumerable.Range(0, spec.ChannelCount)
            .Select(i => SyntheticChannelGenerator.Generate(spec, i, traits, views))
            .ToList();
        return FromChannels(channels, spec.Seed);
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

        return new SyntheticWorld(new ReadOnlyCollection<SyntheticChannel>(channels), Seed);
    }

    public SyntheticChannel? FindChannel(string channelId) => _byChannelId.GetValueOrDefault(channelId);

    public SyntheticChannel? FindByUploadsPlaylist(string uploadsPlaylistId) =>
        _byPlaylistId.GetValueOrDefault(uploadsPlaylistId);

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
            }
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
