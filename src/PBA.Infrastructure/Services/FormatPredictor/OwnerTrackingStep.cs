using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Tracks the owner's own registered channels with the study's tracking code (slice 8 plan, 4.2), under the owner
/// source paired with the client's, and under its own step name, so its day record and ledger rows stay apart from
/// the study's. Registered before discovery: it costs a few units, and a study day that runs out of quota must not
/// leave the owner unread.
/// </summary>
public sealed class OwnerTrackingStep(TrackingStep tracking, IPublicChannelDataSource dataSource) : ICollectorStep
{
    public string Name => CollectorStepNames.OwnerTracking;

    public async Task<StepOutcome> RunAsync(CancellationToken ct) =>
        (await tracking.RunAsync(dataSource.Source.OwnerSourceFor(), ct)).ToOutcome();
}
