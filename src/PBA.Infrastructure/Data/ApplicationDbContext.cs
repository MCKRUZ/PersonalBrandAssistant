using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data;

public class ApplicationDbContext : DbContext, IAppDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    public DbSet<Content> Contents => Set<Content>();
    public DbSet<ContentPlatformPublish> ContentPlatformPublishes => Set<ContentPlatformPublish>();
    public DbSet<IdeaSource> IdeaSources => Set<IdeaSource>();
    public DbSet<Idea> Ideas => Set<Idea>();
    public DbSet<IdeaSighting> IdeaSightings => Set<IdeaSighting>();
    public DbSet<SavedIdea> SavedIdeas => Set<SavedIdea>();
    public DbSet<FeedItem> FeedItems => Set<FeedItem>();
    public DbSet<Digest> Digests => Set<Digest>();
    public DbSet<DigestItem> DigestItems => Set<DigestItem>();
    public DbSet<PlatformCredential> PlatformCredentials => Set<PlatformCredential>();
    public DbSet<BrandProfile> BrandProfiles => Set<BrandProfile>();
    public DbSet<BrandRankingProfile> BrandRankingProfiles => Set<BrandRankingProfile>();
    public DbSet<ChannelMetricSnapshot> ChannelMetricSnapshots => Set<ChannelMetricSnapshot>();
    public DbSet<HeldMedia> HeldMedia => Set<HeldMedia>();
    public DbSet<FormatDefinition> FormatDefinitions => Set<FormatDefinition>();
    public DbSet<DiscoveryRun> DiscoveryRuns => Set<DiscoveryRun>();
    public DbSet<DiscoveryHit> DiscoveryHits => Set<DiscoveryHit>();
    public DbSet<CohortChannel> CohortChannels => Set<CohortChannel>();
    public DbSet<EnrolmentDecision> EnrolmentDecisions => Set<EnrolmentDecision>();
    public DbSet<CohortChannelMetadata> CohortChannelMetadata => Set<CohortChannelMetadata>();
    public DbSet<CohortChannelSnapshot> CohortChannelSnapshots => Set<CohortChannelSnapshot>();
    public DbSet<QuotaLedgerEntry> QuotaLedgerEntries => Set<QuotaLedgerEntry>();
    public DbSet<RetentionRun> RetentionRuns => Set<RetentionRun>();
    public DbSet<CollectorPassRun> CollectorPassRuns => Set<CollectorPassRun>();
    public DbSet<CollectorStepRun> CollectorStepRuns => Set<CollectorStepRun>();
    public DbSet<CollectorRetentionRefusal> CollectorRetentionRefusals => Set<CollectorRetentionRefusal>();
    public DbSet<CohortVideo> CohortVideos => Set<CohortVideo>();
    public DbSet<CohortVideoMetadata> CohortVideoMetadata => Set<CohortVideoMetadata>();
    public DbSet<CohortVideoFlags> CohortVideoFlags => Set<CohortVideoFlags>();
    public DbSet<CohortVideoText> CohortVideoText => Set<CohortVideoText>();
    public DbSet<CohortVideoSnapshot> CohortVideoSnapshots => Set<CohortVideoSnapshot>();
    public DbSet<CohortVideoOutcome> CohortVideoOutcomes => Set<CohortVideoOutcome>();
    public DbSet<CohortChannelTracking> CohortChannelTracking => Set<CohortChannelTracking>();
    public DbSet<VideoLabel> VideoLabels => Set<VideoLabel>();
    public DbSet<LabellerVersionRecord> LabellerVersionRecords => Set<LabellerVersionRecord>();
    public DbSet<LabellingCall> LabellingCalls => Set<LabellingCall>();
    public DbSet<LabelCheckSample> LabelCheckSamples => Set<LabelCheckSample>();
    public DbSet<LabelCheckItem> LabelCheckItems => Set<LabelCheckItem>();
    public DbSet<ModelFeatureSnapshot> ModelFeatureSnapshots => Set<ModelFeatureSnapshot>();
    public DbSet<FormatModelFreeze> FormatModelFreezes => Set<FormatModelFreeze>();
    public DbSet<FormatModelVersion> FormatModelVersions => Set<FormatModelVersion>();
    public DbSet<FormatPrediction> FormatPredictions => Set<FormatPrediction>();
    public DbSet<FormatModelVerdict> FormatModelVerdicts => Set<FormatModelVerdict>();
    public DbSet<FormatVerdictChannel> FormatVerdictChannels => Set<FormatVerdictChannel>();
    public DbSet<OwnerPrediction> OwnerPredictions => Set<OwnerPrediction>();
    public DbSet<OwnerPredictionScore> OwnerPredictionScores => Set<OwnerPredictionScore>();
    public DbSet<OwnerChannelNote> OwnerChannelNotes => Set<OwnerChannelNote>();

    public void SetOriginalValue<TEntity>(TEntity entity, string propertyName, object value)
        where TEntity : class
        => Entry(entity).Property(propertyName).OriginalValue = value;

    // Slice 7's rows are never edited: refuse a modified one before it reaches the database, where a trigger
    // refuses it too (slice 7 plan 4.2).
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AppendOnlyGuard.Check(ChangeTracker);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AppendOnlyGuard.Check(ChangeTracker);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        // pgvector mappings (vector extension + vector(1536) columns) only under the Npgsql provider;
        // the InMemory test provider can't map the Vector provider type.
        if (Database.IsNpgsql())
        {
            PgVectorModelConfiguration.Apply(modelBuilder);
        }

        base.OnModelCreating(modelBuilder);
    }
}
