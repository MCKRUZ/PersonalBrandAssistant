using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// One frozen model at one level, as <c>FormatModelVersion.ModelJson</c> stores it (slice 7 plan 3.3, 4.1). B1 keeps
/// a posterior-mean rate per frozen format and the overall rate for any other; A0, A and B keep their logistic fit
/// and, for A and B, the imputation averages. Everything needed to repeat a prediction exactly is here, plus the
/// training channels per format, for the page.
/// </summary>
public sealed record FittedModel(
    FormatModelKind Kind, long Level, IReadOnlyList<Guid> FormatIds, IReadOnlyList<double>? FormatRates,
    double? OverallRate, LogisticFit? Logistic, Imputation? Imputation, OwnerTable? Owner = null,
    IReadOnlyList<int>? FormatChannels = null)
{
    public double Predict(SnapshotFeatures features, IReadOnlySet<string>? accepted)
    {
        if (Kind == FormatModelKind.B1)
        {
            var index = IndexOf(features.FormatId);
            return index >= 0 ? FormatRates![index] : OverallRate!.Value;
        }
        return Logistic!.Predict(Row(features.FormatId, FeatureSet.Raw(features, Kind, accepted)));
    }

    /// <summary>The design row: one column per frozen format, then the filled raw values.</summary>
    public double[] Row(Guid formatId, double?[] raw)
    {
        var row = new double[FormatIds.Count + raw.Length];
        var index = IndexOf(formatId);
        if (index >= 0)
        {
            row[index] = 1.0;
        }
        var filled = raw.Length == 0 ? [] : Imputation!.Fill(formatId, raw);
        filled.CopyTo(row, FormatIds.Count);
        return row;
    }

    private int IndexOf(Guid formatId)
    {
        for (var i = 0; i < FormatIds.Count; i++)
        {
            if (FormatIds[i] == formatId)
            {
                return i;
            }
        }
        return -1;
    }
}
