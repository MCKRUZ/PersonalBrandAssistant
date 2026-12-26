namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>
/// YouTube changed how views are counted on known dates. Each date means 00:00 UTC, but the change could
/// have happened at any moment that day, so a window that touches a boundary day counts as crossing it.
/// </summary>
public static class ViewCountEpoch
{
    /// <param name="epochs">Boundary dates, ascending and distinct (guaranteed by options validation).</param>
    public static EpochClassification Classify(DateTimeOffset publishedAt, int day, IReadOnlyList<DateOnly> epochs)
    {
        var publishInstant = publishedAt.UtcDateTime;
        var publishDate = DateOnly.FromDateTime(publishInstant);
        var windowEndDate = DateOnly.FromDateTime(publishedAt.AddDays(day).UtcDateTime);

        DateOnly? startedOn = null;
        var crossed = false;
        foreach (var boundary in epochs)
        {
            if (boundary.ToDateTime(TimeOnly.MinValue) <= publishInstant)
                startedOn = boundary;
            if (boundary >= publishDate && boundary <= windowEndDate)
                crossed = true;
        }

        return new EpochClassification(startedOn, crossed);
    }
}
