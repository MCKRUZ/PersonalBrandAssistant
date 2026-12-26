namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>What the "Your channels" section says (slice 8 plan, Q42, Q49, Q50). No em dashes.</summary>
public static class OwnerWording
{
    /// <summary>Beside the form: the window a channel registered now gets, from today's settings.</summary>
    public static string WindowStartsNow(int observationDays) =>
        $"Your {observationDays} days start now. A video posted late still counts, but the days before it are lost.";

    public const string OneChannel = "One channel is one yes or no. It can't show whether a model is right.";

    public const string Brier = "The Brier score is the squared gap between the chance and what happened: 0 is perfect, "
        + "and 0.25 is what a coin flip scores.";

    public const string WorstCase = "A channel that can't be scored also shows a worst case that counts it as a failure. "
        + "This is broader than the study's worst case, which counts only missing results.";

    public const string LaunchSpeed = "The window starts at registration, so it measures how fast you start as well as the format.";

    public const string Locked = "Predictions are locked at registration, before the first video, and are never edited or removed.";

    public static IReadOnlyList<string> Notes => [Locked, OneChannel, Brier, WorstCase, LaunchSpeed];

    public static string Summary(int channels, int min) => channels < min
        ? $"An average appears from {min} scored channels."
        : $"Averages over {channels} scored channels. Calibration is not shown below 20.";

    public const string HasPosted = "This channel has already posted. A prediction made after the first video can't be scored "
        + "honestly, so it can't be registered.";

    public const string InStudy = "This channel is part of the study, so it can't be registered as yours.";

    public const string AlreadyRegistered = "This channel is already registered.";

    public const string NotFound = "YouTube doesn't know this channel ID. Copy it from YouTube Studio.";

    public const string NotApproved = "YouTube hasn't approved the app's use of its data yet, so a real channel can't be "
        + "registered or tracked.";

    public const string NoUploadsList = "YouTube didn't return this channel's uploads list, so it couldn't be checked for videos.";
}
