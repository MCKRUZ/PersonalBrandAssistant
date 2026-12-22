namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Supplies the format seed list. Production reads format-definitions.json; tests pass lists.</summary>
public interface IFormatDefinitionSource
{
    IReadOnlyList<FormatDefinitionSeed> Load();
}
