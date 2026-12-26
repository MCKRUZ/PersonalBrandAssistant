namespace PBA.Infrastructure.Configuration;

/// <summary>Labelling and the owner's hand-check (slice 4). Off by default; live sources also need
/// DerivedMetricsApproved, because a stored label is derived data.</summary>
public sealed class FormatPredictorLabellingOptions
{
    public bool Enabled { get; init; }

    /// <summary>Asked of the app's AI layer at temperature 0. The client can't report which model answered.</summary>
    public string Model { get; init; } = "google/gemini-3.5-flash-lite";

    /// <summary>Stamped on every label. Bump it when the prompt, the formats or the model change: a version's
    /// prompt is fixed on its first run, and a changed prompt stops labelling until the version changes.</summary>
    public string LabellerVersion { get; init; } = "v1";

    /// <summary>Bad answers (not JSON, unknown format or story type) before a video is exhausted.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>Calls of any outcome before a video is exhausted, so a title the model always refuses can't
    /// be retried forever.</summary>
    public int MaxCallsPerVideo { get; init; } = 6;

    /// <summary>LLM calls per Pacific quota day, counted from the call records.</summary>
    public int MaxCallsPerDay { get; init; } = 2000;

    public int MaxRunMinutes { get; init; } = 90;

    /// <summary>Thrown calls in a row that end the run: an outage, a missing key or a spent account.</summary>
    public int ConsecutiveFailureStop { get; init; } = 3;

    public int DelayMs { get; init; } = 500;

    /// <summary>Items in a hand-check sample (the handoff's 100).</summary>
    public int CheckSize { get; init; } = 100;
}
