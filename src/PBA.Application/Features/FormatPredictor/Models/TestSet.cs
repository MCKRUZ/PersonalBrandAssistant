using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>When test enrolment closes and when the one scoring happens (slice 7 plan 5.3).</summary>
public sealed record TestWindow(DateTimeOffset CloseAt, TestCloseReason Reason, DateTimeOffset ScoreAt)
{
    public bool ClosedBy(DateTimeOffset now) => CloseAt <= now;

    public bool ScoreDueBy(DateTimeOffset now) => ScoreAt <= now;
}

/// <summary>
/// The test channels of a freeze. Every input is fixed in the freeze row or in enrolment times, so no one picks the
/// close or the scoring moment. Slots are claimed for good, so a format's Nth enrolment never changes.
/// </summary>
public static class TestSet
{
    /// <summary>The earlier of TestCloseBy and the moment every frozen format reached its slot count.</summary>
    public static TestWindow Window(FormatModelFreeze freeze, FrozenSettings f, IReadOnlyList<ModelChannel> channels)
    {
        var fullAt = freeze.FormatIds.Select(id => FullAt(channels, id, freeze.SlotsPerFormat)).ToList();
        var allFullAt = fullAt.Count > 0 && fullAt.All(x => x is not null) ? fullAt.Max() : null;
        var (close, reason) = allFullAt is { } full && full <= freeze.TestCloseBy
            ? (full, TestCloseReason.SlotsFull)
            : (freeze.TestCloseBy, TestCloseReason.CloseByReached);
        return new TestWindow(close, reason, close.AddDays(f.Outcome.ResultDueDays + freeze.GraceDays));
    }

    /// <summary>
    /// Due after the freeze, enrolled by the close, in a frozen format and among its first N enrolments, ranked over
    /// every channel ever enrolled in that format (training and vanished ones included). Enrolment order.
    /// </summary>
    public static IReadOnlyList<ModelChannel> Members(FormatModelFreeze freeze, FrozenSettings f, IReadOnlyList<ModelChannel> channels,
        TestWindow window)
    {
        var formats = freeze.FormatIds.ToHashSet();
        return [.. channels.Where(c => formats.Contains(c.FormatId))
            .GroupBy(c => c.FormatId)
            .SelectMany(g => Ranked(g).Take(freeze.SlotsPerFormat))
            .Where(c => c.EnrolledAt <= window.CloseAt && c.ResultDueAt(f.Outcome) > freeze.FrozenAt)
            .OrderBy(c => c.EnrolledAt).ThenBy(c => c.Id)];
    }

    private static DateTimeOffset? FullAt(IReadOnlyList<ModelChannel> channels, Guid formatId, int slots)
    {
        var ranked = Ranked(channels.Where(c => c.FormatId == formatId)).ToList();
        return slots > 0 && ranked.Count >= slots ? ranked[slots - 1].EnrolledAt : null;
    }

    private static IEnumerable<ModelChannel> Ranked(IEnumerable<ModelChannel> channels) =>
        channels.OrderBy(c => c.EnrolledAt).ThenBy(c => c.Id);
}
