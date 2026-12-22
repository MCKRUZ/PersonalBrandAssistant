using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// One format entry in format-definitions.json. DeliberatelyPlain is file-only: it records that a format
/// was included as a plain control and is not persisted. The file carries no rating status: confirming a
/// rating is an owner act in the database, so every seeded row starts as Proposed.
/// </summary>
public sealed record FormatDefinitionSeed
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required FormatLength ExpectedLength { get; init; }
    public required IReadOnlyList<string> SearchQueries { get; init; }
    public required int AiFeasibility { get; init; }
    public required int WorkPerVideo { get; init; }
    public bool DeliberatelyPlain { get; init; }
}
