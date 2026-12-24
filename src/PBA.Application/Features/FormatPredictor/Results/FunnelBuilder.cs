using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>Plan section 1's groups plus section 3's outcomes: every found channel lands in exactly one group.</summary>
public static class FunnelBuilder
{
    public static FunnelDto Build(IReadOnlyList<JudgedChannel> channels, IReadOnlyList<FormatDefinition> formats) => new(
        Counts(channels),
        [.. formats.Select(f => new FormatFunnelDto(f.Id, f.Key, Counts([.. channels.Where(c => c.Channel.FormatId == f.Id)])))]);

    public static FunnelCountsDto Counts(IReadOnlyList<JudgedChannel> channels)
    {
        var rejected = channels.Where(c => c.Channel.Rejection is not null).Select(c => c.Channel.Rejection!.Value).ToList();
        var enrolled = channels.Where(c => c.Result is not null).Select(c => c.Result!).ToList();
        var due = enrolled.Where(r => r.Outcome != ChannelOutcome.StillRunning).ToList();
        var missing = enrolled.Where(r => r.Outcome == ChannelOutcome.Missing).ToList();
        int Rejected(RejectionBucket b) => rejected.Count(r => r == b);
        int Outcome(ChannelOutcome o) => enrolled.Count(r => r.Outcome == o);

        return new FunnelCountsDto(
            channels.Count,
            Rejected(RejectionBucket.OverSubscriberCap), Rejected(RejectionBucket.SubscribersHidden),
            Rejected(RejectionBucket.AgeUndeterminable), Rejected(RejectionBucket.TooOld), Rejected(RejectionBucket.StratumFull),
            Rejected(RejectionBucket.EvaluationError), Rejected(RejectionBucket.Unclassified),
            channels.Count(c => c.Result is null && c.Channel.Status == CohortStatus.Vanished),
            channels.Count(c => c.Result is null && c.Channel.Status == CohortStatus.Candidate),
            enrolled.Count,
            new OutcomeCountsDto(Outcome(ChannelOutcome.Success), Outcome(ChannelOutcome.Failure), Outcome(ChannelOutcome.Missing),
                Outcome(ChannelOutcome.PoorlyWatched), Outcome(ChannelOutcome.CrossedViewCountChange), Outcome(ChannelOutcome.Overdue),
                Outcome(ChannelOutcome.StillRunning)),
            due.Count(r => r.IsQuitter),
            new MissingByVideosDto(missing.Count(r => r.WindowVideos == 1), missing.Count(r => r.WindowVideos == 2),
                missing.Count(r => r.WindowVideos >= 3)),
            enrolled.Count(r => r.UploadsAtEnrolmentUnknown),
            enrolled.Sum(r => r.LevelNotStored));
    }
}
