namespace PBA.Application.Common.Interfaces;

// The request and response shapes of IPublicChannelDataSource, kept together in one file.

/// <summary>Discovery is always date-ordered; relevance order would add a winner-biased path.</summary>
public sealed record SearchRequest(string Query, DateTimeOffset PublishedAfter, string? PageToken);

public sealed record SearchPage(IReadOnlyList<SearchHit> Hits, string? NextPageToken);

public sealed record SearchHit(string VideoId, string ChannelId);

/// <summary>
/// No views and no title, by design. <see cref="Subscribers"/> is null when the channel hides its
/// count; the live API rounds it to three significant figures.
/// </summary>
public sealed record ChannelFacts(
    string ChannelId,
    DateTimeOffset AccountCreatedAt,
    long? Subscribers,
    long VideoCount,
    string UploadsPlaylistId);

public sealed record UploadsPage(IReadOnlyList<UploadItem> Items, string? NextPageToken);

/// <summary>The VIDEO's own publish time, not the time it was added to the playlist.</summary>
public sealed record UploadItem(string VideoId, DateTimeOffset VideoPublishedAt);

/// <summary>One videos.batchGetStats item. PublishedAt is the video's own publish time; DurationSeconds is
/// whole seconds. Likes and Comments are null when hidden or disabled.</summary>
public sealed record VideoStats(string VideoId, DateTimeOffset PublishedAt, int DurationSeconds,
    long Views, long? Likes, long? Comments);

/// <summary>One videos.list item: the fields tracking stores as flags and text. No statistics.</summary>
public sealed record VideoDetails(string VideoId, string Title, bool MadeForKids, string CategoryId);
