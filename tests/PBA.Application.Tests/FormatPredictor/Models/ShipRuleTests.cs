using PBA.Application.Features.FormatPredictor.Models;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Models;

// Slice 7 plan Q35, Q36, Q40: A must beat B1 and A0; B must beat A and the model in use; the range is 99%.
public class ShipRuleTests
{
    private static GainFigure G(FormatModelKind candidate, FormatModelKind comparison, double low) =>
        new(candidate, comparison, new RangedValue(low + 0.001, low, low + 0.002), 500);

    private static List<GainFigure> Gains(double aOverB1, double aOverA0, double bOverA, double bOverB1) =>
    [
        G(FormatModelKind.A, FormatModelKind.B1, aOverB1), G(FormatModelKind.A, FormatModelKind.A0, aOverA0),
        G(FormatModelKind.B, FormatModelKind.A, bOverA), G(FormatModelKind.B, FormatModelKind.B1, bOverB1),
    ];

    [Fact]
    public void Decide_ABeatsB1AndA0_Ships()
    {
        var d = ShipRule.Decide(Gains(0.001, 0.001, -0.01, -0.01), 500, 400);

        Assert.Equal(ModelVerdictKind.Ships, d.ModelA);
        Assert.Null(d.AFailed);
    }

    [Fact]
    public void Decide_ABeatsB1ButNotA0_DoesNotShip_AndNamesTheCondition()
    {
        var d = ShipRule.Decide(Gains(0.002, -0.0001, -0.01, -0.01), 500, 400);

        Assert.Equal(ModelVerdictKind.DidNotBeat, d.ModelA);
        Assert.Equal("A did not beat A0", d.AFailed);
    }

    [Fact]
    public void Decide_ALoses_BIsComparedWithB1AsTheModelInUse()
    {
        var d = ShipRule.Decide(Gains(-0.01, -0.01, 0.001, -0.001), 500, 400);

        Assert.Equal(ModelVerdictKind.DidNotBeat, d.ModelB);
        Assert.Equal("B did not beat B1", d.BFailed);
    }

    [Fact]
    public void Decide_AShips_BNeedsOnlyToBeatA()
    {
        var d = ShipRule.Decide(Gains(0.001, 0.001, 0.001, -0.5), 500, 400);

        Assert.Equal(ModelVerdictKind.Ships, d.ModelB);
    }

    [Fact]
    public void Decide_TooFewScored_IsNotEnoughDataForBoth()
    {
        var d = ShipRule.Decide(Gains(0.1, 0.1, 0.1, 0.1), 399, 400);

        Assert.Equal(ModelVerdictKind.NotEnoughData, d.ModelA);
        Assert.Equal(ModelVerdictKind.NotEnoughData, d.ModelB);
    }

    [Fact]
    public void Range_AGainThatClears95ButNot99_DoesNotShipAtTheShipLevel()
    {
        var random = new Random(1);
        var noise = Enumerable.Range(0, 500).Select(_ => (random.NextDouble() - 0.5) * 0.2).ToArray();
        double[]? found = null;
        for (var shift = 0.0; shift < 0.02 && found is null; shift += 0.0002)
        {
            var values = noise.Select(v => v + shift).ToArray();
            if (ModelScoring.Range(values, 0.025, 7).Low > 0 && ModelScoring.Range(values, 0.005, 7).Low <= 0)
            {
                found = values;
            }
        }
        Assert.NotNull(found);

        var gain = new GainFigure(FormatModelKind.A, FormatModelKind.B1, ModelScoring.Range(found, 0.005, 7), 500);
        var a0 = G(FormatModelKind.A, FormatModelKind.A0, 0.01);
        var d = ShipRule.Decide([gain, a0], 500, 400);

        Assert.Equal(ModelVerdictKind.DidNotBeat, d.ModelA);
    }
}
