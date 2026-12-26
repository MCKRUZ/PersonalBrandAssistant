using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Retention;

/// <summary>Every Format Predictor entity and how it expires. The coverage test fails if one is missing.</summary>
public static class RetentionRegistry
{
    public static IReadOnlyDictionary<Type, RetentionRule> Rules { get; } = new Dictionary<Type, RetentionRule>
    {
        [typeof(FormatDefinition)] = new(RetentionClass.Own, nameof(FormatDefinition.CreatedAt), KeptIndefinitely: true),
        [typeof(QuotaLedgerEntry)] = new(RetentionClass.Own, nameof(QuotaLedgerEntry.At)),
        [typeof(RetentionRun)] = new(RetentionClass.Own, nameof(RetentionRun.StartedAt)),
        [typeof(CollectorPassRun)] = new(RetentionClass.Own, nameof(CollectorPassRun.StartedAt)),
        [typeof(CollectorStepRun)] = new(RetentionClass.Own, nameof(CollectorStepRun.EndedAt)),
        [typeof(CollectorRetentionRefusal)] = new(RetentionClass.Own, nameof(CollectorRetentionRefusal.LastAt)),
        [typeof(CohortChannel)] = new(RetentionClass.Derived, nameof(CohortChannel.FirstFoundAt)),
        [typeof(EnrolmentDecision)] = new(RetentionClass.Derived, nameof(EnrolmentDecision.DecidedAt)),
        [typeof(DiscoveryRun)] = new(RetentionClass.Derived, nameof(DiscoveryRun.RanAt)),
        [typeof(DiscoveryHit)] = new(RetentionClass.Derived, nameof(DiscoveryHit.FoundAt)),
        [typeof(CohortChannelMetadata)] = new(RetentionClass.Metadata, nameof(CohortChannelMetadata.RefreshedAt)),
        [typeof(CohortChannelSnapshot)] = new(RetentionClass.Statistics, nameof(CohortChannelSnapshot.CapturedAt)),
        [typeof(CohortVideo)] = new(RetentionClass.Derived, nameof(CohortVideo.FirstSeenAt)),
        [typeof(CohortVideoOutcome)] = new(RetentionClass.Derived, nameof(CohortVideoOutcome.SettledAt)),
        [typeof(CohortChannelTracking)] = new(RetentionClass.Derived, nameof(CohortChannelTracking.StartedAt)),
        [typeof(CohortVideoMetadata)] = new(RetentionClass.Metadata, nameof(CohortVideoMetadata.RefreshedAt)),
        [typeof(CohortVideoFlags)] = new(RetentionClass.Metadata, nameof(CohortVideoFlags.RefreshedAt)),
        [typeof(CohortVideoText)] = new(RetentionClass.Text, nameof(CohortVideoText.RefreshedAt)),
        [typeof(CohortVideoSnapshot)] = new(RetentionClass.Statistics, nameof(CohortVideoSnapshot.CapturedAt)),
        [typeof(VideoLabel)] = new(RetentionClass.Derived, nameof(VideoLabel.FirstAttemptAt)),
        [typeof(LabelCheckSample)] = new(RetentionClass.Derived, nameof(LabelCheckSample.CreatedAt)),
        [typeof(LabelCheckItem)] = new(RetentionClass.Derived, nameof(LabelCheckItem.CreatedAt)),
        [typeof(LabellingCall)] = new(RetentionClass.Own, nameof(LabellingCall.At)),
        [typeof(ModelFeatureSnapshot)] = new(RetentionClass.Derived, nameof(ModelFeatureSnapshot.WrittenAt)),
        [typeof(FormatModelFreeze)] = new(RetentionClass.Derived, nameof(FormatModelFreeze.FrozenAt)),
        [typeof(FormatModelVersion)] = new(RetentionClass.Derived, nameof(FormatModelVersion.CreatedAt)),
        [typeof(FormatPrediction)] = new(RetentionClass.Derived, nameof(FormatPrediction.PredictedAt)),
        [typeof(FormatModelVerdict)] = new(RetentionClass.Derived, nameof(FormatModelVerdict.ScoredAt)),
        [typeof(FormatVerdictChannel)] = new(RetentionClass.Derived, nameof(FormatVerdictChannel.ScoredAt)),
        [typeof(OwnerPrediction)] = new(RetentionClass.Derived, nameof(OwnerPrediction.PredictedAt)),
        [typeof(OwnerPredictionScore)] = new(RetentionClass.Derived, nameof(OwnerPredictionScore.ScoredAt)),
        // Goes only with its channel (slice 8 plan, section 5).
        [typeof(OwnerChannelNote)] = new(RetentionClass.Own, nameof(OwnerChannelNote.WrittenAt), KeptIndefinitely: true),
        [typeof(LabellerVersionRecord)] = new(RetentionClass.Own, nameof(LabellerVersionRecord.CreatedAt), KeptIndefinitely: true),
    }.AsReadOnly();
}
