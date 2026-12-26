using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>The study's existence sweep over the owner's channels, under its own step name (slice 8 plan, 4.2).</summary>
public sealed class OwnerExistenceSweepStep(ExistenceSweepStep sweep, IPublicChannelDataSource dataSource) : ICollectorStep
{
    public string Name => CollectorStepNames.OwnerExistenceSweep;

    public async Task<StepOutcome> RunAsync(CancellationToken ct) =>
        (await sweep.RunAsync(dataSource.Source.OwnerSourceFor(), ct)).ToOutcome();
}
