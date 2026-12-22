namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Decides today's searches: emptiest strata first, one query per format per round, until the search
/// budget is spent. Rotation (the quota day number) cycles each format's queries day by day; extra rounds
/// go a page deeper on the same queries. Pure: no clock, no database.
/// </summary>
public static class DiscoveryPlanner
{
    public static IReadOnlyList<PlannedSearch> Plan(
        IReadOnlyList<PlannerFormat> formats, int stratumTarget, int searchBudget, int rotation)
    {
        if (searchBudget <= 0)
        {
            return [];
        }

        var eligible = formats
            .Where(f => f.Queries.Count > 0 && f.EnrolledCount < stratumTarget)
            .OrderBy(f => f.EnrolledCount)
            .ThenBy(f => f.LastRunAt.HasValue)
            .ThenBy(f => f.LastRunAt)
            .ThenBy(f => f.Key, StringComparer.Ordinal)
            .ToList();
        if (eligible.Count == 0)
        {
            return [];
        }

        var plan = new List<PlannedSearch>(searchBudget);
        for (var round = 0; plan.Count < searchBudget; round++)
        {
            foreach (var format in eligible.TakeWhile(_ => plan.Count < searchBudget))
            {
                var n = format.Queries.Count;
                plan.Add(new PlannedSearch(format.FormatId, format.Queries[(rotation + round) % n], round / n));
            }
        }

        return plan;
    }
}
