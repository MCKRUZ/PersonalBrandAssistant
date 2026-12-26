using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Every stored Format Predictor entity must expire by a rule, on a clock that is always set. An entity
// added without a rule would keep YouTube data forever, so the real model is walked, not a hand list.
public class RetentionCoverageTests
{
    private const string EntityNamespace = "PBA.Domain.Entities.FormatPredictor";

    [Fact]
    public void EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var entities = db.Model.GetEntityTypes()
            .Select(e => e.ClrType)
            .Where(t => t.Namespace == EntityNamespace)
            .ToList();

        Assert.Equal(33, entities.Count);
        foreach (var type in entities)
        {
            Assert.True(RetentionRegistry.Rules.TryGetValue(type, out var rule), $"{type.Name} has no retention rule");
            var clock = type.GetProperty(rule.TimestampProperty);
            Assert.NotNull(clock);
            Assert.Equal(typeof(DateTimeOffset), clock.PropertyType);
        }

        Assert.All(RetentionRegistry.Rules.Keys, key => Assert.Contains(key, entities));
    }

    // The slice 3 tables' classes decide which clock and which approval rule applies, so each is pinned.
    [Theory]
    [InlineData(typeof(CohortVideo), RetentionClass.Derived, nameof(CohortVideo.FirstSeenAt))]
    [InlineData(typeof(CohortVideoMetadata), RetentionClass.Metadata, nameof(CohortVideoMetadata.RefreshedAt))]
    [InlineData(typeof(CohortVideoFlags), RetentionClass.Metadata, nameof(CohortVideoFlags.RefreshedAt))]
    [InlineData(typeof(CohortVideoText), RetentionClass.Text, nameof(CohortVideoText.RefreshedAt))]
    [InlineData(typeof(CohortVideoSnapshot), RetentionClass.Statistics, nameof(CohortVideoSnapshot.CapturedAt))]
    [InlineData(typeof(CohortVideoOutcome), RetentionClass.Derived, nameof(CohortVideoOutcome.SettledAt))]
    [InlineData(typeof(CohortChannelTracking), RetentionClass.Derived, nameof(CohortChannelTracking.StartedAt))]
    [InlineData(typeof(VideoLabel), RetentionClass.Derived, nameof(VideoLabel.FirstAttemptAt))]
    [InlineData(typeof(LabelCheckSample), RetentionClass.Derived, nameof(LabelCheckSample.CreatedAt))]
    [InlineData(typeof(LabelCheckItem), RetentionClass.Derived, nameof(LabelCheckItem.CreatedAt))]
    [InlineData(typeof(LabellingCall), RetentionClass.Own, nameof(LabellingCall.At))]
    [InlineData(typeof(CollectorPassRun), RetentionClass.Own, nameof(CollectorPassRun.StartedAt))]
    [InlineData(typeof(CollectorStepRun), RetentionClass.Own, nameof(CollectorStepRun.EndedAt))]
    [InlineData(typeof(CollectorRetentionRefusal), RetentionClass.Own, nameof(CollectorRetentionRefusal.LastAt))]
    public void RetentionRegistry_TrackingTables_PinClassAndClock(Type entity, RetentionClass expectedClass, string expectedClock)
    {
        Assert.True(RetentionRegistry.Rules.TryGetValue(entity, out var rule), $"{entity.Name} has no retention rule");
        Assert.Equal(expectedClass, rule.Class);
        Assert.Equal(expectedClock, rule.TimestampProperty);
        Assert.False(rule.KeptIndefinitely);
    }

    // Slice 8: owner predictions and scores expire as derived rows; a note goes only with its channel, so it never
    // vanishes while the score it explains is still shown.
    [Theory]
    [InlineData(typeof(OwnerPrediction), RetentionClass.Derived, nameof(OwnerPrediction.PredictedAt), false)]
    [InlineData(typeof(OwnerPredictionScore), RetentionClass.Derived, nameof(OwnerPredictionScore.ScoredAt), false)]
    [InlineData(typeof(OwnerChannelNote), RetentionClass.Own, nameof(OwnerChannelNote.WrittenAt), true)]
    public void RetentionRegistry_OwnerTables_PinClassAndClock(Type entity, RetentionClass expectedClass, string expectedClock,
        bool kept)
    {
        var rule = RetentionRegistry.Rules[entity];
        Assert.Equal(expectedClass, rule.Class);
        Assert.Equal(expectedClock, rule.TimestampProperty);
        Assert.Equal(kept, rule.KeptIndefinitely);
    }

    // The version record holds the hand-check gate slice 5 reads; if it expired, a passed version would look unchecked.
    [Fact]
    public void RetentionRegistry_LabellerVersionRecord_IsOwnAndKept()
    {
        var rule = RetentionRegistry.Rules[typeof(LabellerVersionRecord)];
        Assert.Equal(RetentionClass.Own, rule.Class);
        Assert.True(rule.KeptIndefinitely);
    }
}
