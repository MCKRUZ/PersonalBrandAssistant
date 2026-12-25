using System.Globalization;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>The Models section's sentences (slice 7 plan 5.3, 6). A loss is never worded as proof.</summary>
public static class ModelsWording
{
    public const string NotApproved = "Live data needs derived-metrics approval, so nothing is modelled yet.";

    /// <summary>From section 7: at the 99% range a test of this size finds a moderate effect about 4 times in 10.</summary>
    public const string MissNote = "A test of this size misses a moderate effect about 6 times in 10, so this is not proof the features don't matter.";

    public static readonly IReadOnlyList<LeftOutFeatureDto> LeftOut =
    [
        new("Made for kids and category", "YouTube metadata we delete within 30 days and at once when a video vanishes; "
            + "a vanished video is mostly a failing one, so \"unknown\" would leak the result (Q32)."),
        new("Subscribers at enrolment", "A YouTube statistic deleted when the channel vanishes, so the model would train on survivors."),
        new("Videos posted after enrolment", "Driven by the outcome: channels that do well keep posting (Q34)."),
        new("Day-14 readings", "They are the outcome itself."),
    ];

    public static string Waiting(FreezeGate g, ModelsSettingsView m, long level) => g.Block switch
    {
        FreezeBlock.TooFewChannels => $"Waiting for {m.MinTrainingChannels - g.TrainingChannels} more finished training channels "
            + $"({g.TrainingChannels} of {m.MinTrainingChannels}).",
        FreezeBlock.TooFewSuccesses => $"Waiting for more successes at {level:N0} views: {g.Successes} of the "
            + $"{m.MinTrainingSuccesses} needed.",
        FreezeBlock.TooFewLabels => $"Blocked: {Percent(g.LabelShare)} of training channels with an early video have a usable label; "
            + $"{Percent(m.LabelShareRequired)} needed.",
        _ => "Ready to freeze on the next run.",
    };

    /// <summary>While test enrolment is open the scoring date is the latest it can be: enrolment may close sooner.</summary>
    public static string Frozen(DateTimeOffset frozenAt, int finished, int test, DateTimeOffset scoreAt, bool closed) =>
        $"Frozen on {frozenAt:yyyy-MM-dd}. {finished} of {test} test channels have finished. "
        + $"Scoring on {scoreAt:yyyy-MM-dd}{(closed ? "" : " at the latest")}.";

    /// <summary>
    /// Model A's sentence. "Did not beat B1" only when it didn't; a model that beat B1 and lost to the format-only
    /// model is worded as that. A format-only win over B1 is reported, and B1 stays in use (Q39).
    /// </summary>
    public static string ModelA(ModelVerdictKind v, string? failed, int scored, int minimum, bool aBeatB1, bool a0BeatB1) => v switch
    {
        ModelVerdictKind.Ships => "Model A beat B1 and the format-only model. We use Model A.",
        ModelVerdictKind.DidNotBeat => (aBeatB1 ? "Model A beat B1 but not the format-only model." : "Model A did not beat B1.")
            + $" We use B1. The condition that failed: {failed}."
            + (a0BeatB1 ? " The format-only model beat B1, but it won on how it pools formats, so B1 stays in use." : "")
            + $" {MissNote}",
        _ => NotEnough(scored, minimum),
    };

    public static string ModelB(ModelVerdictKind v, string? failed, int scored, int minimum) => v switch
    {
        ModelVerdictKind.Ships => "Model B beat Model A and the model in use.",
        ModelVerdictKind.DidNotBeat => $"Model B did not beat the models before it. The condition that failed: {failed}. {MissNote}",
        _ => NotEnough(scored, minimum),
    };

    public static string Owner(bool extrapolation, int near) => extrapolation
        ? $"Only {near} training channels started like this (at most 3 uploads and 14 days old), so these figures are an extrapolation."
        : $"{near} training channels started like this (at most 3 uploads and 14 days old).";

    private static string NotEnough(int scored, int minimum) =>
        $"Not enough data: {scored} scored channels, {minimum} needed. B1 stays in use. Testing again needs more slots and a new plan.";

    /// <summary>One decimal, rounded down, so a share just under a bar never reads as the bar itself.</summary>
    private static string Percent(double? share) => share is { } s
        ? (Math.Floor(s * 1000) / 10).ToString("0.#", CultureInfo.InvariantCulture) + "%"
        : "none";
}
