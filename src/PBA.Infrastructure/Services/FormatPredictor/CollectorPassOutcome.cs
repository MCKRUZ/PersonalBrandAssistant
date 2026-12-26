namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What one collector pass did. Only Ran marks the quota day as done.</summary>
public enum CollectorPassOutcome
{
    Disabled,
    RetentionUnhealthy,
    AlreadyRanToday,
    Ran,
}
