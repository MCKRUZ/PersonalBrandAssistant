using PBA.Application.Features.FormatPredictor.Models;
using PBA.Domain.Enums;
using Xunit;
using Xunit.Abstractions;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>
/// Slice 7 plan 8: each world on 20 fixed seeds, 600 training and 1,400 test channels, through the real fit, predict and
/// score code at the 99% range. A real effect must ship nearly always; no effect, format alone or a leak almost never.
/// </summary>
[Trait("Category", "Slow")]
public class PlantedModelWorldTests(ITestOutputHelper output)
{
    private static readonly int[] Seeds = [.. Enumerable.Range(0, 20).Select(i => 5000 + 37 * i)];

    // Stronger than the plan's section 7 "strong" world (1.2, 0.8, 0.8), so 20 seeds can show it.
    private static readonly WorldSpec Strong = new(Shorts: 1.6, Pace: 1.1, StorySd: 1.1);

    private int ShipsA(WorldSpec w, string name) => Count(w, name, d => d.ModelA);

    private int ShipsB(WorldSpec w, string name) => Count(w, name, d => d.ModelB);

    private int Count(WorldSpec w, string name, Func<ShipRule.Decision, ModelVerdictKind> pick)
    {
        var ships = Seeds.Count(seed => pick(PlantedModelWorld.Run(w, seed)) == ModelVerdictKind.Ships);
        output.WriteLine($"{name}: ships in {ships} of {Seeds.Length}");
        return ships;
    }

    [Fact]
    public void FeaturesMatterStrongly_ModelAShips() => Assert.InRange(ShipsA(Strong, "strong"), 16, 20);

    [Fact]
    public void FormatOnly_ModelARarelyShips() => Assert.InRange(ShipsA(new WorldSpec(), "format only"), 0, 3);

    [Fact]
    public void NoEffect_ModelARarelyShips() => Assert.InRange(ShipsA(new WorldSpec(FormatSd: 0), "no effect"), 0, 3);

    [Fact]
    public void SilenceLeak_IsRemovedByImputation() =>
        Assert.InRange(ShipsA(new WorldSpec(SilenceLeak: 0.6), "silence"), 0, 3);

    [Fact]
    public void SilenceLeak_WithAVisibleFlag_IsSeen() =>
        Assert.InRange(ShipsA(new WorldSpec(SilenceLeak: 0.6, SilenceFlag: true), "silence, flagged"), 16, 20);

    [Fact]
    public void VanishingLeak_ModelARarelyShips() => Assert.InRange(ShipsA(new WorldSpec(VanishLeak: 0.6), "vanishing"), 0, 3);

    [Fact]
    public void EarlyViewsMatter_ModelBShips() => Assert.InRange(ShipsB(new WorldSpec(EarlyViews: 1.5), "early views"), 16, 20);

    [Fact]
    public void EarlyViewsAreNoise_ModelBRarelyShips() => Assert.InRange(ShipsB(new WorldSpec(EarlyNoise: true), "early noise"), 0, 3);
}
