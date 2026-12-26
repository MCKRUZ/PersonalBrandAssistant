using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Scores the owner's settled predictions (slice 8 plan, 4.3), after the owner tracking steps in the same pass. It makes
/// no YouTube calls and has no quota cost; only Error reruns.
/// </summary>
public sealed class OwnerScoringStep(
    ApplicationDbContext db,
    IFormatPredictorSettingsReader settings,
    TimeProvider timeProvider,
    ILogger<OwnerScoringStep> logger) : ICollectorStep
{
    public string Name => CollectorStepNames.OwnerScoring;

    public async Task<StepOutcome> RunAsync(CancellationToken ct)
    {
        try
        {
            var report = await OwnerScoring.RunAsync(db, settings.Read(), timeProvider.GetUtcNow(), ct);
            logger.LogInformation("Owner scoring run: {Scored} of {Open} open predictions scored; ended {Ending}",
                report.Scored, report.Open, report.Ending);
            return new StepOutcome(report.Ending, report.Scored, report.Scored, 0);
        }
        finally
        {
            // The pass shares this context; scores left staged by a failed save must not reach the next step's save.
            db.ChangeTracker.Clear();
        }
    }
}
