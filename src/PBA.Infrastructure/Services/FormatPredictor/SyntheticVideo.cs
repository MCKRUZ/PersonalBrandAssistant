namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// One fake upload. <see cref="Views"/> is the final count the growth curve approaches, held for the
/// view-blindness and tracking tests; <see cref="ViewsAt"/> is what the fixture reports at a given instant.
/// </summary>
public sealed record SyntheticVideo(string VideoId, DateTimeOffset PublishedAt, long Views)
{
    public int DurationSeconds { get; init; } = 600;

    public bool MadeForKids { get; init; }

    public string CategoryId { get; init; } = "22";

    public string Title { get; init; } = $"Synthetic video {VideoId}";

    /// <summary>Removed or made private; gone at and after this instant. Null if it never vanishes.</summary>
    public DateTimeOffset? VanishedAt { get; init; }

    /// <summary>Time constant of the growth curve: views at age a are Views * (1 - e^(-a / tau)).</summary>
    public double GrowthTauDays { get; init; } = 3.0;

    /// <summary>Added to the publish time the uploads page reports; stats and visibility use the true time.</summary>
    public TimeSpan ListedPublishSkew { get; init; } = TimeSpan.Zero;

    public bool IsPublicAt(DateTimeOffset now) => PublishedAt <= now && (VanishedAt is null || VanishedAt > now);

    /// <summary>Floored, so a reading never exceeds <see cref="Views"/> and never falls as the video ages.</summary>
    public long ViewsAt(DateTimeOffset now)
    {
        var ageDays = (now - PublishedAt).TotalDays;
        return ageDays <= 0 ? 0 : (long)Math.Floor(Views * (1 - Math.Exp(-ageDays / GrowthTauDays)));
    }
}
