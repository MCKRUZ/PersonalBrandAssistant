namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>One fake upload. Views are held for the view-blindness test only; no seam record exposes them.</summary>
public sealed record SyntheticVideo(string VideoId, DateTimeOffset PublishedAt, long Views);
