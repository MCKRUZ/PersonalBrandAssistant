namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>Turns a view count into one reached/not-reached flag per configured level.</summary>
public static class ViewLevels
{
    /// <summary>One flag per level, in the levels' order; a level counts as reached at or above it.</summary>
    public static IReadOnlyList<bool> Reached(long views, IReadOnlyList<long> levels) =>
        levels.Select(level => views >= level).ToArray();
}
