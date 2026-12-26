using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The last collector step (slice 7 plan 5.1): feature records, the one freeze, predictions and the one scoring.
/// It makes no YouTube calls and has no quota cost; none of its endings fails a quota day (Q26), and only Error reruns.
/// </summary>
public sealed class ModellingStep(
    ApplicationDbContext db,
    IFormatPredictorSettingsReader settings,
    TimeProvider timeProvider,
    ILogger<ModellingStep> logger) : ICollectorStep
{
    public string Name => CollectorStepNames.Modelling;

    public async Task<StepOutcome> RunAsync(CancellationToken ct)
    {
        var report = await ModellingRunner.RunAsync(db, settings.Read(), timeProvider.GetUtcNow(), ct);
        logger.LogInformation("Modelling run: {Snapshots} feature records, {Predictions} predictions, froze {Froze}, scored {Scored}; "
            + "ended {Ending}, gate {Block}", report.Snapshots, report.Predictions, report.Froze, report.Scored, report.Ending,
            report.Gate?.Block.ToString() ?? "n/a");
        var work = report.Snapshots + report.Predictions;
        return new StepOutcome(report.Ending, work, work, 0);
    }
}
