namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Scoped: the collector step running in this pass's scope, set by the collector before each step and read by
/// the meter, so each ledger row says which step spent it. Null outside a pass.
/// </summary>
public sealed class CollectorStepContext
{
    public string? Current { get; set; }
}
