namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>One search the planner chose. PageIndex 0 is the first page; higher values follow page tokens.</summary>
public sealed record PlannedSearch(Guid FormatDefinitionId, string Query, int PageIndex);
