using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor.Results;

/// <summary>A window video to seed: whether it reached 10,000 by day 14 (null for a missing reading), and how.</summary>
internal sealed record SeedVideo(bool? Reached, ReadingStatus Status = ReadingStatus.OnTime, bool LikelyShort = false,
    bool RemovedBeforeDayFourteen = false);

/// <summary>Seeds the results tables in the shapes the real pipeline writes. Every channel enrolled 91 days before
/// Now, so its result is due, unless the caller says otherwise.</summary>
internal static class ResultsSeed
{
    public static readonly DateTimeOffset DueEnrolment = Now.AddDays(-91);
    private static int _number;

    public static CohortChannel Enrolled(ApplicationDbContext db, Guid format, IReadOnlyList<SeedVideo> videos,
        DateTimeOffset? enrolledAt = null, int? uploadsSeen = 5, double? pace = 2, int checks = 62, bool tracked = true,
        int age = 30, DataSource source = DataSource.Fixture)
    {
        var at = enrolledAt ?? DueEnrolment;
        var channel = NewChannel(format, CohortStatus.Enrolled, at, source, at, age, uploadsSeen, pace);
        db.CohortChannels.Add(channel);
        if (tracked)
        {
            db.CohortChannelTracking.Add(new CohortChannelTracking
            {
                CohortChannelId = channel.Id, StartedAt = at, Source = source, UploadsChecksSucceeded = checks,
                WindowClosedAt = at.AddDays(62),
            });
        }

        foreach (var (video, i) in videos.Select((v, i) => (v, i)))
        {
            AddVideo(db, channel, video, at.AddDays(1 + i), source);
        }

        return channel;
    }

    public static CohortChannel Rejected(ApplicationDbContext db, Guid format, EnrolmentRule failed, DataSource source = DataSource.Fixture)
    {
        var channel = NewChannel(format, CohortStatus.Rejected, DueEnrolment, source);
        db.CohortChannels.Add(channel);
        var order = EnrolmentRules.EvaluationOrder.ToList();
        db.EnrolmentDecisions.Add(new EnrolmentDecision
        {
            CohortChannelId = channel.Id, Outcome = EnrolmentOutcome.Rejected, DecidedAt = DueEnrolment, RulesVersion = "test",
            Source = source,
            Reasons = [.. order.Select((rule, i) => new EnrolmentReasonResult(rule,
                rule == failed ? RuleResult.Failed : i < order.IndexOf(failed) ? RuleResult.Passed : RuleResult.NotEvaluated))],
        });
        return channel;
    }

    public static CohortChannel NotEnrolled(ApplicationDbContext db, Guid format, CohortStatus status)
    {
        var channel = NewChannel(format, status, DueEnrolment, DataSource.Fixture);
        db.CohortChannels.Add(channel);
        return channel;
    }

    public static FormatDefinition AddFormat(ApplicationDbContext db, string key, FormatLength length = FormatLength.Long,
        int ai = 4, int work = 2)
    {
        var format = new FormatDefinition
        {
            Key = key, Name = key.ToUpperInvariant(), Description = key, IsActive = true, CreatedAt = Now,
            ExpectedLength = length, AiFeasibility = ai, WorkPerVideo = work,
        };
        db.FormatDefinitions.Add(format);
        return format;
    }

    /// <summary>A format with n channels of 5 window videos each, k of them succeeding.</summary>
    public static void Channels(ApplicationDbContext db, Guid format, int k, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var reached = i < k;
            Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(reached), 5)]);
        }
    }

    private static CohortChannel NewChannel(Guid format, CohortStatus status, DateTimeOffset at, DataSource source,
        DateTimeOffset? enrolledAt = null, int? age = null, int? uploadsSeen = null, double? pace = null) => new()
    {
        ChannelId = (source == DataSource.Fixture ? "FIXTURE_RS" : "UCRS") + Interlocked.Increment(ref _number),
        StratumFormatId = format, Status = status, FirstFoundAt = at, Source = source, EnrolledAt = enrolledAt,
        AgeAtEnrolmentDays = age, UploadsSeenAtEnrolment = uploadsSeen, UploadsPerWeekAtEnrolment = pace,
    };

    private static void AddVideo(ApplicationDbContext db, CohortChannel channel, SeedVideo v, DateTimeOffset published, DataSource source)
    {
        var due = published.AddDays(14);
        var video = new CohortVideo
        {
            VideoId = (source == DataSource.Fixture ? "FIXTURE_V" : "V") + Interlocked.Increment(ref _number),
            CohortChannelId = channel.Id, FirstSeenAt = published, SettleBy = due.AddDays(2), EarlySettleBy = published.AddDays(4),
            Status = v.RemovedBeforeDayFourteen ? VideoTrackingStatus.Vanished : VideoTrackingStatus.Finished,
            VanishedAt = v.RemovedBeforeDayFourteen ? due.AddDays(-2) : null,
            AbsentSince = v.RemovedBeforeDayFourteen ? due.AddDays(-3) : null, LikelyShort = v.LikelyShort, Source = source,
        };
        db.CohortVideos.Add(video);
        var missing = v.Reached is null || v.RemovedBeforeDayFourteen;
        db.CohortVideoOutcomes.Add(new CohortVideoOutcome
        {
            CohortVideoId = video.Id, Day = 14, SettledAt = due, DueAt = due,
            Status = missing ? ReadingStatus.Missing : v.Status, Level1 = 1_000, Level2 = 10_000, Level3 = 100_000,
            ReachedLevel1 = missing ? null : true, ReachedLevel2 = missing ? null : v.Reached,
            ReachedLevel3 = missing ? null : false, LikelyShort = v.LikelyShort, Source = source,
        });
        db.CohortVideoOutcomes.Add(new CohortVideoOutcome
        {
            CohortVideoId = video.Id, Day = 3, SettledAt = published.AddDays(3), DueAt = published.AddDays(3),
            Status = ReadingStatus.OnTime, Level1 = 1_000, Level2 = 10_000, Level3 = 100_000,
            ReachedLevel1 = true, ReachedLevel2 = true, ReachedLevel3 = true, Source = source,
        });
    }
}
