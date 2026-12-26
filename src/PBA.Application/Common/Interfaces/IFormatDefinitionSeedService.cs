namespace PBA.Application.Common.Interfaces;

/// <summary>
/// Inserts Format Predictor formats whose Key is missing. Never updates, reactivates or deletes an
/// existing row, so owner edits always stand. Returns the number of rows inserted.
/// </summary>
public interface IFormatDefinitionSeedService
{
    Task<int> SeedAsync(CancellationToken cancellationToken = default);
}
