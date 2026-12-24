namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>The truth planted for one channel of a <see cref="PlantedOutcomeSpec"/> world.</summary>
public sealed record PlantedChannel(
    string ChannelId,
    string Query,
    bool Success,
    bool Quitter,
    bool Missing,
    bool Vanishes,
    IReadOnlyList<string> WindowVideoIds);
