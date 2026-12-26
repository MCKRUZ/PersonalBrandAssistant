using PBA.Application.Features.FormatPredictor.Queries;

namespace PBA.Infrastructure.Configuration;

/// <summary>How slice 5 judges channels and names formats. Every default is the owner's settled answer
/// (plan section 3, Q17 to Q22, approved 2026-12-23); changing one changes what the page says.</summary>
public sealed class FormatPredictorResultsOptions
{
    /// <summary>Q18: share of window days with a successful uploads check below which a channel is
    /// poorly watched and left out.</summary>
    public double PoorCoverageShare { get; init; } = 0.8;

    /// <summary>Q17: share of window videos with no settled day-14 reading above which the channel's
    /// result is missing.</summary>
    public double MissingShareLimit { get; init; } = 0.5;

    /// <summary>Q19: the spread test must reach p below this before any format is named.</summary>
    public double SpreadTestAlpha { get; init; } = 0.10;

    /// <summary>Q19: chance the leader beats every other format, in the headline and the worst case.</summary>
    public double BestFormatProbability { get; init; } = 0.9;

    /// <summary>Q22: when every format's upper bound is below this, the page says no format is a good bet.</summary>
    public double GoodBetThreshold { get; init; } = 0.10;

    /// <summary>Q20: upload-per-week cut points for the posting pace split, ascending. Not initialised because
    /// the configuration binder adds configured items to an existing list; null means <see cref="DefaultPaceBands"/>.</summary>
    public IReadOnlyList<double>? PaceBands { get; init; }

    /// <summary>Draws from the B1 posterior per page load.</summary>
    public int Draws { get; init; } = 8000;

    /// <summary>Bootstrap runs behind the spread test's p value.</summary>
    public int BootstrapRuns { get; init; } = 500;

    public static IReadOnlyList<double> DefaultPaceBands { get; } = [1, 3];

    public IReadOnlyList<double> PaceBandsOrDefault() => PaceBands ?? DefaultPaceBands;

    /// <summary>The retention limits ride along so the page can say how long its inputs are kept.</summary>
    public ResultsSettingsView ToView(FormatPredictorRetentionOptions retention) => new(
        PoorCoverageShare, MissingShareLimit, SpreadTestAlpha, BestFormatProbability, GoodBetThreshold,
        PaceBandsOrDefault().ToArray(), Draws, BootstrapRuns,
        retention.UnapprovedDays - retention.SafetyMarginDays, retention.ApprovedMonths);
}
