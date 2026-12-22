namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>A format as the discovery planner sees it: its queries, how full its stratum is, and when it was last searched.</summary>
public sealed record PlannerFormat(Guid FormatId, string Key, IReadOnlyList<string> Queries, int EnrolledCount, DateTimeOffset? LastRunAt);
