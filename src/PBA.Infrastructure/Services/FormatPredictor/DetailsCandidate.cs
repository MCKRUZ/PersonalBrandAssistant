namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>A tracked video with no flags row yet.</summary>
public sealed record DetailsCandidate(Guid Id, string VideoId, DateTimeOffset FirstSeenAt);
