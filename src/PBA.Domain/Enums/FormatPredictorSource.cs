namespace PBA.Domain.Enums;

/// <summary>Which public-channel data source the Format Predictor is configured to use. Separate from
/// DataSource (per-row provenance, which also has Unknown); the values match so mapping is a cast.</summary>
public enum FormatPredictorSource
{
    Fixture = 1,
    YouTubeApi = 2
}
