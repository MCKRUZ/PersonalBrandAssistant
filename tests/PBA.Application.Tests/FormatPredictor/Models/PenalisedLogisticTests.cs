using PBA.Application.Features.FormatPredictor.Models;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Models;

// The fit behind A0, A and B (slice 7 plan 3.3): it must recover a planted effect, shrink toward the overall rate as
// the penalty grows, and give the same model for the same rows.
public class PenalisedLogisticTests
{
    private static (List<double[]> Rows, List<double> Outcomes) Planted(int n, double intercept, double weight, int seed)
    {
        var random = new Random(seed);
        var rows = new List<double[]>();
        var outcomes = new List<double>();
        for (var i = 0; i < n; i++)
        {
            var x = (random.NextDouble() * 2) - 1;
            rows.Add([x, random.NextDouble()]);
            outcomes.Add(random.NextDouble() < PenalisedLogistic.Sigmoid(intercept + (weight * x)) ? 1 : 0);
        }
        return (rows, outcomes);
    }

    [Fact]
    public void Fit_ManyRowsSmallPenalty_RecoversThePlantedWeights()
    {
        var (rows, outcomes) = Planted(20_000, -1.0, 2.0, 7);

        var fit = PenalisedLogistic.Fit(rows, outcomes, 1.0);

        Assert.InRange(fit.Intercept, -1.15, -0.85);
        Assert.InRange(fit.Weights[0], 1.8, 2.2);
        Assert.InRange(fit.Weights[1], -0.2, 0.2);
    }

    [Fact]
    public void Fit_LargerPenalty_ShrinksTheWeightTowardZero()
    {
        var (rows, outcomes) = Planted(300, -1.0, 2.0, 11);

        var loose = PenalisedLogistic.Fit(rows, outcomes, 1.0);
        var tight = PenalisedLogistic.Fit(rows, outcomes, 64.0);

        Assert.True(Math.Abs(tight.Weights[0]) < Math.Abs(loose.Weights[0]) / 2);
    }

    [Fact]
    public void Fit_PenaltyNeverTouchesTheIntercept_SoTheOverallRateHolds()
    {
        var (rows, outcomes) = Planted(2_000, -2.0, 0.0, 3);

        var fit = PenalisedLogistic.Fit(rows, outcomes, 1_000_000.0);

        Assert.Equal(outcomes.Average(), PenalisedLogistic.Sigmoid(fit.Intercept), 1e-4);
    }

    [Fact]
    public void FitWithChosenPenalty_SameRows_GivesTheSameModel()
    {
        var (rows, outcomes) = Planted(600, -1.5, 1.0, 5);

        var first = PenalisedLogistic.FitWithChosenPenalty(rows, outcomes);
        var second = PenalisedLogistic.FitWithChosenPenalty(rows, outcomes);

        Assert.Equal(first.Penalty, second.Penalty);
        Assert.Equal(first.Intercept, second.Intercept);
        Assert.Equal(first.Weights, second.Weights);
        Assert.Contains(first.Penalty, PenalisedLogistic.Penalties);
    }

    [Fact]
    public void Sigmoid_ExtremeInputs_StaysFinite()
    {
        Assert.Equal(1.0, PenalisedLogistic.Sigmoid(1_000));
        Assert.Equal(0.0, PenalisedLogistic.Sigmoid(-1_000));
    }
}
