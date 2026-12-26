namespace PBA.Application.Features.ChannelAnalytics.Dtos;

/// <summary>
/// How often the study's "at most MaxSeconds means likely Short" guess is wrong on the owner's connected channel
/// (format predictor slice 8 plan, section 6). Counts compare the guess with YouTube's own content type for each video
/// in the Analytics top-videos report; live streams, stories and unspecified videos are counted apart.
/// </summary>
public sealed record ShortGuessCheckDto(
    int MaxSeconds, DateOnly From, DateOnly To, int Uploads, bool UploadsCapped, int Reported, int NoAnalyticsRow,
    ShortGuessCountsDto Counts, ShortGuessErrorDto GuessedShort, ShortGuessErrorDto GuessedLong,
    int LiveStreams, int Stories, int Unspecified, int NoLength, IReadOnlyList<string> Limits, DateTimeOffset ComputedAt);

/// <summary>YouTube's type against the guess: Shorts guessed Short, long videos guessed Short, and so on.</summary>
public sealed record ShortGuessCountsDto(int ShortsGuessedShort, int LongGuessedShort, int ShortsGuessedLong, int LongGuessedLong);

/// <summary>Of the videos given this guess, how many were the other type, as a share with its 90% range.
/// Share and range are null when no video got this guess.</summary>
public sealed record ShortGuessErrorDto(int Videos, int Wrong, double? Share, double? Low, double? High);
