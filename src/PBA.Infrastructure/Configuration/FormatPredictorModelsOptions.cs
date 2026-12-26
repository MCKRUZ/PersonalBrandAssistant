using PBA.Application.Features.FormatPredictor.Queries;

namespace PBA.Infrastructure.Configuration;

/// <summary>
/// How slice 7 builds and tests Models A and B. Every default is the plan's (claude-plan-slice-7.md, Q37, Q40, Q41,
/// approved 2026-12-24); changing one changes what the test means, and a freeze stores the values it used.
/// </summary>
public sealed class FormatPredictorModelsOptions
{
    /// <summary>Model A predicts at day 21 after enrolment, Model B at day 30 (plan 3.1).</summary>
    public int AsOfDaysA { get; init; } = 21;
    public int AsOfDaysB { get; init; } = 30;
    /// <summary>Q33: early content is at most this many window videos published by this day.</summary>
    public int EarlyDays { get; init; } = 21;
    public int EarlyVideos { get; init; } = 3;
    /// <summary>A feature record waits this long for its early videos' labels.</summary>
    public int LabelWaitDays { get; init; } = 7;
    /// <summary>Q37: the freeze needs this many finished training channels with this many successes.</summary>
    public int MinTrainingChannels { get; init; } = 600;
    public int MinTrainingSuccesses { get; init; } = 20;
    /// <summary>Q41: share of training channels that posted early that need a usable label.</summary>
    public double LabelShareRequired { get; init; } = 0.8;
    /// <summary>Q37: fewer scored test channels than this is "not enough data".</summary>
    public int MinScoredChannels { get; init; } = 400;
    /// <summary>Q40: one-sided tail of the ship range; 0.005 is a 99% range.</summary>
    public double RangeTail { get; init; } = 0.005;
    /// <summary>Q37: test enrolment closes this long after the freeze at the latest; scoring waits a grace period
    /// after the last result is due.</summary>
    public int TestCloseDays { get; init; } = 280;
    public int GraceDays { get; init; } = 7;
    /// <summary>Refits behind the owner table's ranges (plan 6).</summary>
    public int Refits { get; init; } = 200;
    public int Seed { get; init; } = 7;

    public ModelsSettingsView ToView() => new(AsOfDaysA, AsOfDaysB, EarlyDays, EarlyVideos, LabelWaitDays,
        MinTrainingChannels, MinTrainingSuccesses, LabelShareRequired, MinScoredChannels, RangeTail, TestCloseDays, GraceDays,
        Refits, Seed);
}
