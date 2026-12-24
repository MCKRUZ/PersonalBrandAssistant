using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>Saves a freeze's one verdict and its scored channels (plan 5.3). Never edited; a unique index stops a second.</summary>
public static class VerdictWriter
{
    public static async Task<IReadOnlyDictionary<(Guid VersionId, Guid ChannelId), double>> PredictionsAsync(IAppDbContext db,
        LoadedFreeze freeze, CancellationToken ct)
    {
        var versionIds = freeze.Versions.Select(v => v.Row.Id).ToList();
        return await db.FormatPredictions.AsNoTracking().Where(p => versionIds.Contains(p.VersionId))
            .ToDictionaryAsync(p => (p.VersionId, p.CohortChannelId), p => p.Probability, ct);
    }

    public static async Task<Guid> WriteAsync(IAppDbContext db, LoadedFreeze freeze, TestWindow window, int testChannels,
        VerdictDraft draft, DateTimeOffset now, CancellationToken ct)
    {
        var verdict = new FormatModelVerdict
        {
            Id = Guid.NewGuid(), FreezeId = freeze.Row.Id, TestClosedAt = window.CloseAt, CloseReason = window.Reason, ScoredAt = now,
            ModelA = draft.Decision.ModelA, ModelB = draft.Decision.ModelB, TestChannels = testChannels,
            ScoredChannels = draft.HeadlineScored.Count, FiguresJson = ModelJson.Write(draft.Figures),
            // Copied, never rehashed: jsonb reorders keys, so the stored text no longer matches the hash.
            OutcomeSettingsHash = freeze.Row.OutcomeSettingsHash, Source = freeze.Row.Source,
        };
        db.FormatModelVerdicts.Add(verdict);
        foreach (var c in draft.HeadlineScored)
        {
            db.FormatVerdictChannels.Add(new FormatVerdictChannel
            {
                VerdictId = verdict.Id, CohortChannelId = c.ChannelId, Succeeded = c.Succeeded, ScoredAt = now, Source = freeze.Row.Source,
            });
        }
        await db.SaveChangesAsync(ct);
        return verdict.Id;
    }
}
