using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The planner decides where the day's search quota goes. Emptiest strata first is what lets every format
// fill toward its target; the budget cap is what keeps discovery inside the day's search calls.
public class DiscoveryPlannerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    private static PlannerFormat F(string key, int enrolled, DateTimeOffset? lastRunAt = null, params string[] queries) =>
        new(Guid.NewGuid(), key, queries.Length == 0 ? [$"{key}-q"] : queries, enrolled, lastRunAt);

    [Fact]
    public void Planner_EmptiestStrataFirst()
    {
        var (ten, zero, five) = (F("a", 10), F("b", 0), F("c", 5));

        var plan = DiscoveryPlanner.Plan([ten, zero, five], stratumTarget: 50, searchBudget: 3, rotation: 0);

        Assert.Equal([zero.FormatId, five.FormatId, ten.FormatId], plan.Select(p => p.FormatDefinitionId));
    }

    [Fact]
    public void Planner_FullStrataGetNoSearches()
    {
        var atTarget = F("full", 50);
        var overTarget = F("over", 60);
        var noQueries = new PlannerFormat(Guid.NewGuid(), "none", [], 0, null);
        var open = F("open", 3);

        var plan = DiscoveryPlanner.Plan([atTarget, overTarget, noQueries, open], 50, 5, 0);

        Assert.All(plan, p => Assert.Equal(open.FormatId, p.FormatDefinitionId));
        Assert.Empty(DiscoveryPlanner.Plan([atTarget, overTarget, noQueries], 50, 90, 0));
    }

    [Fact]
    public void Planner_NeverExceedsDailySearchCeiling()
    {
        var formats = new[] { F("a", 0), F("b", 1), F("c", 2) };

        Assert.Equal(7, DiscoveryPlanner.Plan(formats, 50, 7, 0).Count);
        Assert.Equal(90, DiscoveryPlanner.Plan(formats, 50, 90, 0).Count);
        Assert.Empty(DiscoveryPlanner.Plan(formats, 50, 0, 0));
        Assert.Empty(DiscoveryPlanner.Plan(formats, 50, -3, 0));
    }

    [Fact]
    public void Planner_TiesBrokenByLeastRecentlyRunThenKey()
    {
        var recent = F("a-recent", 2, T0);
        var older = F("b-older", 2, T0.AddDays(-3));
        var neverZ = F("z-never", 2);
        var neverM = F("m-never", 2);

        var plan = DiscoveryPlanner.Plan([recent, older, neverZ, neverM], 50, 4, 0);

        Assert.Equal([neverM.FormatId, neverZ.FormatId, older.FormatId, recent.FormatId], plan.Select(p => p.FormatDefinitionId));
    }

    [Fact]
    public void Planner_QueriesRotateByDay_ExtraRoundsPageDeeper()
    {
        var format = F("a", 0, null, "q0", "q1");

        Assert.Equal("q0", DiscoveryPlanner.Plan([format], 50, 1, 0).Single().Query);
        Assert.Equal("q1", DiscoveryPlanner.Plan([format], 50, 1, 1).Single().Query);
        Assert.Equal("q0", DiscoveryPlanner.Plan([format], 50, 1, 2).Single().Query);
        Assert.Equal([("q1", 0), ("q0", 0), ("q1", 1), ("q0", 1)],
            DiscoveryPlanner.Plan([format], 50, 4, 1).Select(p => (p.Query, p.PageIndex)));
    }
}
