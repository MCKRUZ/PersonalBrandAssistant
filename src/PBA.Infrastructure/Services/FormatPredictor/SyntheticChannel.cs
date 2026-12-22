namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>One fake channel in a <see cref="SyntheticWorld"/>.</summary>
/// <param name="Subscribers">Null when the channel hides its count. Reported exactly, never rounded.</param>
/// <param name="Queries">Search queries that find this channel's videos; may overlap across formats.</param>
/// <param name="VanishedAt">Null if it never vanishes; at or after this instant the API stops returning it.</param>
/// <param name="Uploads">Any order; the fixture source sorts.</param>
public sealed record SyntheticChannel(
    string ChannelId,
    string UploadsPlaylistId,
    DateTimeOffset AccountCreatedAt,
    long? Subscribers,
    IReadOnlyList<string> Queries,
    DateTimeOffset? VanishedAt,
    IReadOnlyList<SyntheticVideo> Uploads);
