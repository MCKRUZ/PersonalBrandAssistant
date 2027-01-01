using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Common.Interfaces;

public interface IAppDbContext
{
    DbSet<Content> Contents { get; }
    DbSet<ContentPlatformPublish> ContentPlatformPublishes { get; }
    DbSet<PlatformCredential> PlatformCredentials { get; }
    DbSet<BrandProfile> BrandProfiles { get; }
    DbSet<BrandRankingProfile> BrandRankingProfiles { get; }
    DbSet<Idea> Ideas { get; }
    DbSet<IdeaSighting> IdeaSightings { get; }
    DbSet<SavedIdea> SavedIdeas { get; }
    DbSet<IdeaSource> IdeaSources { get; }
    DbSet<FeedItem> FeedItems { get; }
    DbSet<Digest> Digests { get; }
    DbSet<DigestItem> DigestItems { get; }
    DbSet<ChannelMetricSnapshot> ChannelMetricSnapshots { get; }

    /// <summary>Video bytes of a clip PBA is holding until its hand-over moment.</summary>
    DbSet<HeldMedia> HeldMedia { get; }
    DbSet<FormatDefinition> FormatDefinitions { get; }
    DbSet<DiscoveryRun> DiscoveryRuns { get; }
    DbSet<DiscoveryHit> DiscoveryHits { get; }
    DbSet<CohortChannel> CohortChannels { get; }
    DbSet<EnrolmentDecision> EnrolmentDecisions { get; }
    DbSet<CohortChannelMetadata> CohortChannelMetadata { get; }
    DbSet<CohortChannelSnapshot> CohortChannelSnapshots { get; }
    DbSet<QuotaLedgerEntry> QuotaLedgerEntries { get; }
    DbSet<CollectorPassRun> CollectorPassRuns { get; }
    DbSet<CollectorStepRun> CollectorStepRuns { get; }
    DbSet<CollectorRetentionRefusal> CollectorRetentionRefusals { get; }
    DbSet<RetentionRun> RetentionRuns { get; }
    DbSet<CohortVideo> CohortVideos { get; }
    DbSet<CohortVideoMetadata> CohortVideoMetadata { get; }
    DbSet<CohortVideoFlags> CohortVideoFlags { get; }
    DbSet<CohortVideoText> CohortVideoText { get; }
    DbSet<CohortVideoSnapshot> CohortVideoSnapshots { get; }
    DbSet<CohortVideoOutcome> CohortVideoOutcomes { get; }
    DbSet<CohortChannelTracking> CohortChannelTracking { get; }
    DbSet<VideoLabel> VideoLabels { get; }
    DbSet<LabellerVersionRecord> LabellerVersionRecords { get; }
    DbSet<LabellingCall> LabellingCalls { get; }
    DbSet<LabelCheckSample> LabelCheckSamples { get; }
    DbSet<LabelCheckItem> LabelCheckItems { get; }
    DbSet<ModelFeatureSnapshot> ModelFeatureSnapshots { get; }
    DbSet<FormatModelFreeze> FormatModelFreezes { get; }
    DbSet<FormatModelVersion> FormatModelVersions { get; }
    DbSet<FormatPrediction> FormatPredictions { get; }
    DbSet<FormatModelVerdict> FormatModelVerdicts { get; }
    DbSet<FormatVerdictChannel> FormatVerdictChannels { get; }
    DbSet<OwnerPrediction> OwnerPredictions { get; }
    DbSet<OwnerPredictionScore> OwnerPredictionScores { get; }
    DbSet<OwnerChannelNote> OwnerChannelNotes { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Sets the change-tracker ORIGINAL value of a tracked entity's property — used to seed an
    /// optimistic-concurrency token (e.g. the xmin token, whose setter is private) with the client's value
    /// so EF detects a stale token. A narrow port: keeps EF's change-tracker surface in Infrastructure
    /// rather than exposing it to the whole application layer.</summary>
    void SetOriginalValue<TEntity>(TEntity entity, string propertyName, object value) where TEntity : class;
}
