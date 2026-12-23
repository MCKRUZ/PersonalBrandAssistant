using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// The hand-check's numbers. Expected bounds are the 90% Wilson score interval computed independently
// (z = 1.6448536269514722) and rounded to 6 places.
public class LabelAgreementTests
{
    [Theory]
    [InlineData(85, 100, 0.782097, 0.899463)]
    [InlineData(100, 100, 0.973657, 1.0)]
    [InlineData(0, 100, 0.0, 0.026343)]
    [InlineData(9, 10, 0.652281, 0.977365)]
    [InlineData(1, 1, 0.269866, 1.0)]
    public void Wilson90_MatchesIndependentValues(int agreements, int answered, double low, double high)
    {
        var rate = LabelAgreement.Rate(agreements, answered);

        Assert.NotNull(rate);
        Assert.Equal((double)agreements / answered, rate.Value.Point, 9);
        Assert.Equal(low, rate.Value.Low, 6);
        Assert.Equal(high, rate.Value.High, 6);
        Assert.Equal(answered, rate.Value.Answered);
    }

    [Fact]
    public void Rate_NothingAnswered_IsNull()
    {
        Assert.Null(LabelAgreement.Rate(0, 0));
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(11, 10)]
    public void Rate_ImpossibleCounts_Throw(int agreements, int answered)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LabelAgreement.Rate(agreements, answered));
    }

    // Gate order: fixture first, then too few answers, then both fields against the threshold.
    [Theory]
    [InlineData(true, 100, 100, 100, LabelCheckGate.NotOnRealData)]
    [InlineData(true, 10, 0, 0, LabelCheckGate.NotOnRealData)]
    [InlineData(false, 79, 79, 79, LabelCheckGate.InsufficientAnswers)]
    [InlineData(false, 80, 68, 68, LabelCheckGate.Passed)]
    [InlineData(false, 100, 85, 85, LabelCheckGate.Passed)]
    [InlineData(false, 100, 84, 100, LabelCheckGate.Failed)]
    [InlineData(false, 100, 100, 84, LabelCheckGate.Failed)]
    public void Gate_FollowsTheOrder(bool fixture, int answered, int formatAgreements, int storyAgreements, LabelCheckGate expected)
    {
        var gate = LabelAgreement.Gate(fixture, requestedSize: 100, answered, formatAgreements, storyAgreements);

        Assert.Equal(expected, gate);
    }

    // The 80% floor is of the requested size, so a sample that shrank at draw time can't pass on fewer answers.
    [Fact]
    public void Gate_FloorIsOfTheRequestedSize()
    {
        Assert.Equal(LabelCheckGate.InsufficientAnswers,
            LabelAgreement.Gate(fixture: false, requestedSize: 100, answered: 40, formatAgreements: 40, storyAgreements: 40));
    }
}
