namespace PBA.Domain.Enums;

/// <summary>
/// What a data source means (slice 8 plan, section 3). A synthetic source is either fixture value: code that
/// asks "is this synthetic?" must ask here, never compare with <see cref="DataSource.Fixture"/> alone, or an
/// owner fixture row would pass for live data. The owner sources pair with the cohort source they are read with.
/// </summary>
public static class DataSourceRules
{
    public static bool IsFixture(this DataSource source) =>
        source is DataSource.Fixture or DataSource.OwnerFixture;

    public static bool IsOwner(this DataSource source) =>
        source is DataSource.OwnerFixture or DataSource.OwnerYouTubeApi;

    /// <summary>The owner source read with a cohort source: Fixture with OwnerFixture, YouTubeApi with OwnerYouTubeApi.</summary>
    public static DataSource OwnerSourceFor(this DataSource cohortSource) => cohortSource switch
    {
        DataSource.Fixture => DataSource.OwnerFixture,
        DataSource.YouTubeApi => DataSource.OwnerYouTubeApi,
        _ => throw new ArgumentOutOfRangeException(nameof(cohortSource), cohortSource, "Only a cohort source has an owner source."),
    };
}
