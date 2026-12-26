using PBA.Application.Features.FormatPredictor.Retention;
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

        Assert.Equal(9, entities.Count);
        foreach (var type in entities)
        {
            Assert.True(RetentionRegistry.Rules.TryGetValue(type, out var rule), $"{type.Name} has no retention rule");
            var clock = type.GetProperty(rule.TimestampProperty);
            Assert.NotNull(clock);
            Assert.Equal(typeof(DateTimeOffset), clock.PropertyType);
        }

        Assert.All(RetentionRegistry.Rules.Keys, key => Assert.Contains(key, entities));
    }
}
