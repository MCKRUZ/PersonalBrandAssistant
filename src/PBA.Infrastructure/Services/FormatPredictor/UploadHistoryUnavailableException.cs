namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>The upload history failed for a reason that is not a stop; the channel records a failed attempt.</summary>
public sealed class UploadHistoryUnavailableException(string? code)
    : Exception($"Upload history could not be read: {code ?? "unknown error"}");
