using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Infrastructure.Data;

/// <summary>
/// The tables slice 7 never edits (plan 4.2): feature records, freezes, fitted versions, predictions, verdicts and
/// verdict channels; and slice 8's owner predictions, their scores and the owner's notes (slice 8 plan, section 5). A modified row is refused here with a clear error, before the database trigger would refuse it.
/// Deletes are left to retention.
/// </summary>
public static class AppendOnlyGuard
{
    public static IReadOnlySet<Type> Types { get; } = new HashSet<Type>
    {
        typeof(ModelFeatureSnapshot), typeof(FormatModelFreeze), typeof(FormatModelVersion),
        typeof(FormatPrediction), typeof(FormatModelVerdict), typeof(FormatVerdictChannel),
        typeof(OwnerPrediction), typeof(OwnerPredictionScore), typeof(OwnerChannelNote),
    };

    public static void Check(ChangeTracker tracker)
    {
        var edited = tracker.Entries()
            .FirstOrDefault(e => e.State == EntityState.Modified && Types.Contains(e.Metadata.ClrType));
        if (edited is not null)
        {
            throw new InvalidOperationException(
                $"{edited.Metadata.ClrType.Name} rows are never edited once saved (slice 7 plan 4.2).");
        }
    }
}
