namespace PBA.Domain.Enums;

/// <summary>Where a stored row's data came from. Unknown (0) is treated as live data. Fixture's and OwnerFixture's values are hard-coded in database check constraints: never renumber.</summary>
public enum DataSource
{
    Unknown = 0,
    Fixture = 1,
    YouTubeApi = 2,

    /// <summary>The owner's own channels in a fixture world (slice 8). Never part of the study's figures.</summary>
    OwnerFixture = 3,

    /// <summary>The owner's own channels, read live (slice 8). Never part of the study's figures.</summary>
    OwnerYouTubeApi = 4
}
