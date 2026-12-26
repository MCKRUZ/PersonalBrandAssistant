using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Tracking;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>A found channel, its epoch and, when enrolled, its result. An enrolled channel's epoch is the one in
/// force at enrolment; any other channel's is the one in force when it was found.</summary>
public sealed record JudgedChannel(LoadedChannel Channel, DateOnly? Epoch, ChannelResult? Result);

public static class CohortJudge
{
    public static OutcomeSettings SettingsFor(FormatPredictorSettingsView s, long level, bool onTimeOnly) => new(
        level, s.Tracking.ObservationDays, s.Tracking.UploadsGraceDays, s.Tracking.ReadingDay, s.Tracking.LateToleranceDays,
        s.Tracking.ViewCountEpochs, s.Results.PoorCoverageShare, s.Results.MissingShareLimit, onTimeOnly);

    public static IReadOnlyList<JudgedChannel> Judge(IReadOnlyList<LoadedChannel> channels, OutcomeSettings settings,
        DateTimeOffset now) => [.. channels.Select(c => Judge(c, settings, now))];

    private static JudgedChannel Judge(LoadedChannel c, OutcomeSettings settings, DateTimeOffset now)
    {
        if (c.EnrolledAt is not { } enrolledAt)
        {
            return new JudgedChannel(c, ViewCountEpoch.Classify(c.FirstFoundAt, 0, settings.ViewCountEpochs).EpochStartedOn, null);
        }

        var facts = new ChannelResultFacts(enrolledAt, c.Status, c.WindowClosedAt, c.UploadsSeenAtEnrolment, c.ChecksSucceeded,
            c.Videos);
        var result = ChannelOutcomeRule.Evaluate(facts, settings, now);
        return new JudgedChannel(c, result.Epoch, result);
    }
}
