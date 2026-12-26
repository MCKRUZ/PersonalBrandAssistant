namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Generation parameters for <see cref="SyntheticWorld.Generate"/>. The defaults give a mixed population
/// that reaches every enrolment outcome: channels under and over 25,000 subscribers, hidden counts,
/// fewer than 3 uploads, first uploads under and over 120 days old, reused accounts, a few channels
/// past the upload paging cap, and channels that vanish before and after the anchor.
/// </summary>
public sealed record SyntheticWorldSpec
{
    public required int Seed { get; init; }

    /// <summary>The "now" that generated ages and publish times are relative to.</summary>
    public required DateTimeOffset Anchor { get; init; }

    public required IReadOnlyList<string> Queries { get; init; }

    public int ChannelCount { get; init; } = 200;

    /// <summary>Chance a channel also matches a second query, which produces cross-format overlap.</summary>
    public double ExtraQueryProbability { get; init; } = 0.2;

    public double HiddenSubscriberFraction { get; init; } = 0.1;

    public double VanishedFraction { get; init; } = 0.06;

    /// <summary>How far either side of the anchor a vanishing channel disappears.</summary>
    public int VanishWindowDays { get; init; } = 30;

    public (int Min, int Max) AccountAgeDays { get; init; } = (10, 900);

    /// <summary>Upper bound on the delay from account creation to first upload, capped by the account's age.</summary>
    public int MaxFirstUploadDelayDays { get; init; } = 600;

    public (int Min, int Max) UploadCount { get; init; } = (0, 40);

    /// <summary>Fraction of channels given <see cref="HighUploadCount"/> uploads, past the paging cap.</summary>
    public double HighUploadFraction { get; init; } = 0.02;

    public int HighUploadCount { get; init; } = 600;

    public (double Min, double Max) DaysBetweenUploads { get; init; } = (0.25, 7.0);

    /// <summary>Drawn log-uniformly, so small and large channels are both common.</summary>
    public (long Min, long Max) Subscribers { get; init; } = (1, 300_000);

    /// <summary>Drawn log-uniformly from a separate random stream.</summary>
    public (long Min, long Max) ViewsPerVideo { get; init; } = (1, 500_000);

    // Slice 3 traits. Each is drawn from its own stream, and none changes slice 2 output at its default.

    /// <summary>Uploads may be scheduled up to this many days after <see cref="Anchor"/>; 0 is the slice 2 squeeze.</summary>
    public int UploadHorizonDays { get; init; }

    /// <summary>Chance a video's duration is 15 to 180 s; otherwise 181 to 1,800 s.</summary>
    public double ShortFraction { get; init; } = 0.4;

    public double MadeForKidsFraction { get; init; } = 0.05;

    /// <summary>Uniform range for the growth curve's time constant.</summary>
    public (double Min, double Max) GrowthTauDays { get; init; } = (1.0, 6.0);

    /// <summary>Chance a video is removed or made private.</summary>
    public double VideoVanishedFraction { get; init; }

    /// <summary>A vanishing video goes U(0, window] days after publish, never at publish.</summary>
    public int VideoVanishWindowDays { get; init; } = 30;

    /// <summary>Slice 5: when set, every channel is generated with a planted result instead (see
    /// <see cref="PlantedOutcomeSpec"/>). Null, the default, leaves every earlier world unchanged.</summary>
    public PlantedOutcomeSpec? Planted { get; init; }
}
