using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// The "should I start this?" table shown when Model A is in use (slice 7 plan 6): A's chance for a channel as the
/// cohort first sees one (1 upload, age 0, the pace <see cref="EnrolmentRules.UploadsPerWeek"/> gives for that)
/// posting long videos or Shorts, story types at the training mix. Each chance has a 90% range from refits on
/// resampled training channels, made at the freeze. NearCount says how many training channels sit near that row.
/// </summary>
public sealed record OwnerTable(IReadOnlyList<OwnerCell> Cells, int NearCount, int Refits)
{
    public const int DefaultRefits = 200;
    public const int NearUploads = 3;
    public const int NearAgeDays = 14;
    public const int FewNear = 30;

    public static OwnerTable Build(FittedModel a, IReadOnlyList<TrainingChannel> rows, IReadOnlySet<string>? accepted,
        int refits, int seed)
    {
        var level = a.Level;
        var outcomes = rows.Select(c => c.Succeeded[level] ? 1.0 : 0.0).ToList();
        var design = rows.Select(c => a.Row(c.A.FormatId, FeatureSet.Raw(c.A, FormatModelKind.A, accepted))).ToList();
        var random = new Random(seed);
        var fits = Enumerable.Range(0, refits).Select(_ =>
        {
            var pick = Enumerable.Range(0, rows.Count).Select(_ => random.Next(rows.Count)).ToList();
            return PenalisedLogistic.Fit([.. pick.Select(i => design[i])], [.. pick.Select(i => outcomes[i])], a.Logistic!.Penalty);
        }).ToList();
        var cells = a.FormatIds.Select(f => new OwnerCell(f,
            Chance(a, fits, f, shorts: false), Chance(a, fits, f, shorts: true))).ToList();
        var near = rows.Count(c => c.A.UploadsSeen <= NearUploads && c.A.AgeDays <= NearAgeDays);
        return new OwnerTable(cells, near, refits);
    }

    /// <summary>The row's raw values: 1 upload, age 0, the enrolment pace for that, all long or all Shorts, and the
    /// training story mix (the overall imputation averages). Built through <see cref="FeatureSet"/>, so its
    /// transforms match training.</summary>
    public static double?[] NewChannelRaw(FittedModel a, bool shorts)
    {
        var now = DateTimeOffset.UnixEpoch;
        var pace = EnrolmentRules.UploadsPerWeek(1, now, now);
        var video = new SnapshotVideo(Guid.Empty, shorts, null, null, null, null, false);
        var raw = FeatureSet.Raw(new SnapshotFeatures(Guid.Empty, 1, pace, 0, [video]), FormatModelKind.A, null);
        for (var i = FeatureSet.FirstMixColumn; i < raw.Length; i++)
        {
            raw[i] = a.Imputation!.Overall[i];
        }
        return raw;
    }

    private static RateRange Chance(FittedModel a, List<LogisticFit> fits, Guid format, bool shorts)
    {
        var row = a.Row(format, NewChannelRaw(a, shorts));
        var draws = fits.Select(f => f.Predict(row)).Order().ToArray();
        return new RateRange(a.Logistic!.Predict(row), Quantiles.OfSorted(draws, 0.05), Quantiles.OfSorted(draws, 0.95));
    }
}

/// <summary>One format's row: A's chance with a 90% range for a long-video plan and for a Shorts plan.</summary>
public sealed record OwnerCell(Guid FormatId, RateRange Long, RateRange Shorts);
