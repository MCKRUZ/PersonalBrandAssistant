namespace PBA.Domain.Enums;

/// <summary>Where a stored row's data came from. Unknown (0) is treated as live data. Fixture's value is hard-coded in a database check constraint: never renumber.</summary>
public enum DataSource
{
    Unknown = 0,
    Fixture = 1,
    YouTubeApi = 2
}
