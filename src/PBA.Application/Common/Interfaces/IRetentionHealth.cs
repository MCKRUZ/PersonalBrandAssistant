using PBA.Application.Features.FormatPredictor.Retention;

namespace PBA.Application.Common.Interfaces;

public interface IRetentionHealth
{
    /// <summary>"Can't delete, don't collect": the collector refuses to run unless this is healthy.</summary>
    Task<RetentionHealthVerdict> CheckAsync(CancellationToken ct);
}
