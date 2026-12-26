using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// Every FormatPredictor enum is stored as an int. DataSource.Fixture's and ReadingStatus.Missing's values
// are hard-coded in Postgres check constraints and Unknown = 0 means "treat as live", so reordering a member would
// silently relabel existing rows. This pins each member's stored value and each enum's size.
public class StoredEnumValuesTests
{
    public static TheoryData<Type, string, int> Members => new()
    {
        { typeof(FormatLength), "LikelyShort", 0 }, { typeof(FormatLength), "Long", 1 }, { typeof(FormatLength), "Either", 2 },
        { typeof(RatingStatus), "Proposed", 0 }, { typeof(RatingStatus), "ConfirmedByOwner", 1 },
        { typeof(CohortStatus), "Candidate", 0 }, { typeof(CohortStatus), "Enrolled", 2 },
        { typeof(CohortStatus), "Rejected", 3 }, { typeof(CohortStatus), "Vanished", 4 },
        { typeof(EnrolmentOutcome), "Enrolled", 0 }, { typeof(EnrolmentOutcome), "Rejected", 1 },
        { typeof(EnrolmentOutcome), "Vanished", 3 },
        { typeof(EnrolmentRule), "Subscribers", 0 }, { typeof(EnrolmentRule), "SubscribersVisible", 1 },
        { typeof(EnrolmentRule), "UploadHistoryAffordable", 2 }, { typeof(EnrolmentRule), "StratumCapacity", 3 },
        { typeof(EnrolmentRule), "Age", 4 },
        { typeof(RuleResult), "Passed", 0 }, { typeof(RuleResult), "Failed", 1 }, { typeof(RuleResult), "NotEvaluated", 2 },
        { typeof(DataSource), "Unknown", 0 }, { typeof(DataSource), "Fixture", 1 }, { typeof(DataSource), "YouTubeApi", 2 },
        { typeof(DataSource), "OwnerFixture", 3 }, { typeof(DataSource), "OwnerYouTubeApi", 4 },
        { typeof(QuotaBucket), "Shared", 0 }, { typeof(QuotaBucket), "Search", 1 }, { typeof(QuotaBucket), "BatchGetStats", 2 },
        { typeof(QuotaCallOutcome), "Reserved", 0 }, { typeof(QuotaCallOutcome), "Succeeded", 1 },
        { typeof(QuotaCallOutcome), "Failed", 2 }, { typeof(QuotaCallOutcome), "QuotaExceeded", 3 },
        { typeof(QuotaCallOutcome), "RateLimited", 4 },
        { typeof(RetentionClass), "Own", 0 }, { typeof(RetentionClass), "Derived", 1 }, { typeof(RetentionClass), "Metadata", 2 },
        { typeof(RetentionClass), "Statistics", 3 }, { typeof(RetentionClass), "Text", 4 },
        { typeof(VideoTrackingStatus), "Tracking", 0 }, { typeof(VideoTrackingStatus), "Finished", 1 },
        { typeof(VideoTrackingStatus), "Vanished", 2 },
        { typeof(ReadingStatus), "OnTime", 0 }, { typeof(ReadingStatus), "Late", 1 }, { typeof(ReadingStatus), "Missing", 2 },
        { typeof(StoryType), "FictionalStory", 0 }, { typeof(StoryType), "TrueStory", 1 }, { typeof(StoryType), "ListOrRanking", 2 },
        { typeof(StoryType), "HowTo", 3 }, { typeof(StoryType), "Explainer", 4 }, { typeof(StoryType), "Compilation", 5 },
        { typeof(StoryType), "Other", 6 },
        { typeof(LabelCheckGate), "NotOnRealData", 0 }, { typeof(LabelCheckGate), "InsufficientAnswers", 1 },
        { typeof(LabelCheckGate), "Passed", 2 }, { typeof(LabelCheckGate), "Failed", 3 },
        { typeof(LabelCheckDropReason), "TitleGone", 0 }, { typeof(LabelCheckDropReason), "TitleChanged", 1 },
        { typeof(LabelCheckDropReason), "VideoDeleted", 2 },
        { typeof(FormatModelKind), "B1", 0 }, { typeof(FormatModelKind), "A0", 1 }, { typeof(FormatModelKind), "A", 2 },
        { typeof(FormatModelKind), "B", 3 },
        { typeof(ModelVerdictKind), "Ships", 0 }, { typeof(ModelVerdictKind), "DidNotBeat", 1 },
        { typeof(ModelVerdictKind), "NotEnoughData", 2 },
        { typeof(TestCloseReason), "SlotsFull", 0 }, { typeof(TestCloseReason), "CloseByReached", 1 },
        { typeof(OwnerPredictionKind), "B0", 0 }, { typeof(OwnerPredictionKind), "B1", 1 }, { typeof(OwnerPredictionKind), "A", 2 },
        { typeof(OwnerPlannedLength), "Long", 0 }, { typeof(OwnerPlannedLength), "Shorts", 1 },
        { typeof(OwnerEnding), "Success", 0 }, { typeof(OwnerEnding), "Failure", 1 }, { typeof(OwnerEnding), "NeverStarted", 2 },
        { typeof(OwnerEnding), "MissingReadings", 3 }, { typeof(OwnerEnding), "PoorlyWatched", 4 },
        { typeof(OwnerEnding), "CrossedViewCountChange", 5 },
    };

    // Owner decision Q23 removed deferral and the 3-upload rule. Their numbers may sit in old rows or stored
    // reasons, so they must never be given to a new member.
    [Theory]
    [InlineData(typeof(CohortStatus), 1)]
    [InlineData(typeof(EnrolmentOutcome), 2)]
    [InlineData(typeof(EnrolmentRule), 5)]
    public void StoredEnums_RemovedValues_AreNeverReused(Type enumType, int removed)
    {
        Assert.False(Enum.IsDefined(enumType, removed));
    }

    [Theory]
    [MemberData(nameof(Members))]
    public void StoredEnums_NumericValues_ArePinned(Type enumType, string member, int expected)
    {
        var value = Enum.Parse(enumType, member);

        Assert.Equal(expected, Convert.ToInt32(value));
    }

    [Theory]
    [InlineData(typeof(FormatLength), 3)]
    [InlineData(typeof(RatingStatus), 2)]
    [InlineData(typeof(CohortStatus), 4)]
    [InlineData(typeof(EnrolmentOutcome), 3)]
    [InlineData(typeof(EnrolmentRule), 5)]
    [InlineData(typeof(RuleResult), 3)]
    [InlineData(typeof(DataSource), 5)]
    [InlineData(typeof(QuotaBucket), 3)]
    [InlineData(typeof(QuotaCallOutcome), 5)]
    [InlineData(typeof(RetentionClass), 5)]
    [InlineData(typeof(VideoTrackingStatus), 3)]
    [InlineData(typeof(ReadingStatus), 3)]
    [InlineData(typeof(StoryType), 7)]
    [InlineData(typeof(LabelCheckGate), 4)]
    [InlineData(typeof(LabelCheckDropReason), 3)]
    [InlineData(typeof(FormatModelKind), 4)]
    [InlineData(typeof(ModelVerdictKind), 3)]
    [InlineData(typeof(TestCloseReason), 2)]
    [InlineData(typeof(OwnerPredictionKind), 3)]
    [InlineData(typeof(OwnerPlannedLength), 2)]
    [InlineData(typeof(OwnerEnding), 6)]
    public void StoredEnums_MemberCount_IsPinned(Type enumType, int expectedCount)
    {
        Assert.Equal(expectedCount, Enum.GetValues(enumType).Length);
    }
}
