namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>An enrolled channel due an uploads check. Null LastSuccessfulCheckAt means never checked successfully.</summary>
public sealed record UploadsCandidate(Guid CohortChannelId, string ChannelId, DateTimeOffset? LastSuccessfulCheckAt);
