namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>One stored or about-to-be-stored view count for a video, at the instant it was read.</summary>
public sealed record ViewReading(DateTimeOffset CapturedAt, long Views);
