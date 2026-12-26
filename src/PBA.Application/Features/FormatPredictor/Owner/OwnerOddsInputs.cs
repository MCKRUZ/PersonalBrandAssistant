using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>One format's headline count at registration; FormatId is null for B0's overall count.</summary>
public sealed record OwnerFormatCount(Guid? FormatId, int Successes, int Channels);

/// <summary>
/// What produced a B1 or B0 figure (slice 8 plan, section 5), so it can be recomputed exactly: B1 is
/// <c>B1Estimator.Fit(Counts, Draws, Seed)</c> read at the registered format's index, in this order; B0 is the
/// Jeffreys range of its one count and has no draws. CutOff is the moment the cohort was read.
/// </summary>
public sealed record OwnerOddsInputs(IReadOnlyList<OwnerFormatCount> Counts, int? Draws, int? Seed, DateTimeOffset CutOff);

/// <summary>What produced a Model A figure: the freeze and frozen version it was read from, and the table's
/// near-channel count and refits.</summary>
public sealed record OwnerModelAInputs(Guid FreezeId, Guid VersionId, int NearCount, int Refits, DateTimeOffset CutOff);

/// <summary>Builds the stored prediction row; the database sets PredictedAt.</summary>
internal static class OwnerPredictionRow
{
    public static OwnerPrediction Build(Guid channelId, OwnerPredictionKind kind, Guid? versionId, Guid? formatId,
        OwnerPlannedLength length, double probability, double low, double high, int channels, int? successes, int? failures,
        DateOnly? epoch, OutcomeSettings settings, string inputsJson, DataSource source)
    {
        var settingsJson = ModelJson.Write(settings);
        return new OwnerPrediction
        {
            CohortChannelId = channelId, Kind = kind, ModelVersionId = versionId, Level = settings.Level, FormatId = formatId,
            PlannedLength = length, Probability = probability, Low = low, High = high, Channels = channels,
            Successes = successes, Failures = failures, Epoch = epoch, OutcomeSettingsJson = settingsJson,
            OutcomeSettingsHash = ModelJson.Hash(settingsJson), InputsJson = inputsJson, Source = source,
        };
    }
}
