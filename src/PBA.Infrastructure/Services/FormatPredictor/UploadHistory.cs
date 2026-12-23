namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What enrolment learned from a channel's upload history. StopCode is set only for a refusal.</summary>
public sealed record UploadHistory(DateTimeOffset? FirstUploadAt, long Count, bool Complete, string? StopCode);
