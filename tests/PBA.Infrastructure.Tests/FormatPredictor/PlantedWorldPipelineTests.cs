using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Results;
using Xunit;
using Xunit.Abstractions;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 5 plan 7.2 and 7.3: a world whose answer is known, run through whole collector windows (discovery,
// enrolment, tracking, labelling) on Postgres, then read through the results query. The planted rate is the
// headline rate among channels not planted missing, so the counts must match the truth exactly.
[Trait("Category", "Slow")]
public class PlantedWorldPipelineTests(PlantedWinnerRun run, ITestOutputHelper output) : IClassFixture<PlantedWinnerRun>
{
    [Fact]
    public void Run_TimesRecorded_PageUnderTwoSeconds()
    {
        output.WriteLine($"collector run {run.RunTime}, page {run.PageTime}");
        Assert.True(run.PageTime < TimeSpan.FromSeconds(2), $"page took {run.PageTime}");
    }

    [Fact]
    public void Funnel_AddsUpAgainstThePlantedWorld() => PlantedChecks.FunnelMatchesTruth(run);

    [Fact]
    public void EveryFormat_CountsExactlyThePlantedResults() => PlantedChecks.RowsMatchTruth(run);

    [Fact]
    public void PlantedRates_AtLeastFourOfSixInsideTheirRanges()
    {
        var inside = run.Page.Formats.Count(f =>
        {
            var planted = run.Rates[int.Parse(f.Key["planted-".Length..], System.Globalization.CultureInfo.InvariantCulture)];
            output.WriteLine($"{f.Key}: planted {planted:P0}, ours {f.Rates.Headline.Low:P1} to {f.Rates.Headline.High:P1}");
            return planted >= f.Rates.Headline.Low && planted <= f.Rates.Headline.High;
        });

        Assert.True(inside >= 4, $"{inside} of 6 planted rates inside their ranges");
    }

    [Fact]
    public void PlantedBestFormat_IsNamed()
    {
        Assert.Equal(VerdictKinds.Named, run.Page.Verdict.Kind);
        Assert.Equal("Planted 0", run.Page.Verdict.BestFormatName);
    }

    [Fact]
    public void WorstCase_IsTheHeadlineWithEveryPlantedMissingChannelCountedAsAFailure()
    {
        var missing = run.EnrolledTruth().SelectMany(g => g).Count(p => p.Missing);
        var headline = run.Page.B0.Headline;
        var worst = run.Page.B0.WorstCase;

        Assert.True(missing > 0);
        Assert.Equal(headline.Successes, worst.Successes);
        Assert.Equal(headline.Failures + missing, worst.Failures);
        Assert.Equal((double)headline.Successes / (headline.N + missing), worst.RawShare!.Value, 12);
        Assert.True(worst.Estimate < headline.Estimate);
    }

    [Fact]
    public void Optimistic_LeavesOutExactlyThePlantedQuitters()
    {
        var quitters = run.EnrolledTruth().SelectMany(g => g).Count(p => p.Quitter);

        Assert.True(quitters > 0);
        Assert.Equal(quitters, run.Page.Funnel.Overall.Quitters);
        Assert.Equal(run.Page.B0.Headline.N - quitters, run.Page.B0.Optimistic.N);
    }

    [Fact]
    public void LabelledView_Shown_AndAgreesWithThePlantedFormatsUpToTheNoise()
    {
        var view = run.Page.Labelled;
        Assert.True(view.Shown, view.WithheldReason);
        foreach (var row in view.Agreement)
        {
            output.WriteLine($"{row.Key}: same {row.Same} other {row.Other} mixed {row.Mixed} none {row.None} few {row.TooFewLabels}");
            Assert.InRange(row.Agreement!.Value, 0.8, 1.0);
        }

        Assert.Contains(view.Agreement, r => r.Other + r.Mixed > 0);
        Assert.Equal(6, view.Rows.Count);
    }
}

[Trait("Category", "Slow")]
public class PlantedEqualWorldPipelineTests(PlantedEqualRun run) : IClassFixture<PlantedEqualRun>
{
    [Fact]
    public void EqualRates_NameNoFormat()
    {
        Assert.NotEqual(VerdictKinds.Named, run.Page.Verdict.Kind);
        Assert.Null(run.Page.Verdict.BestFormatId);
    }

    [Fact]
    public void Funnel_AddsUpAgainstThePlantedWorld() => PlantedChecks.FunnelMatchesTruth(run);

    [Fact]
    public void EveryFormat_CountsExactlyThePlantedResults() => PlantedChecks.RowsMatchTruth(run);
}

internal static class PlantedChecks
{
    public static void FunnelMatchesTruth(PlantedRunFixture run)
    {
        var funnel = run.Page.Funnel.Overall;
        var eligible = run.EligibleByFormat();
        var truth = run.EnrolledTruth().SelectMany(g => g).ToList();
        var hidden = run.World.Channels.Count(c => c.Subscribers is null);

        Assert.Equal(PlantedWorld.ChannelCount, funnel.Found);
        Assert.Equal(hidden, funnel.SubscribersHidden);
        Assert.Equal(PlantedWorld.ChannelCount - hidden - eligible.Values.Sum(), funnel.OverSubscriberCap);
        Assert.Equal(eligible.Values.Sum(n => Math.Max(0, n - PlantedWorld.StratumTarget)), funnel.FormatFull);
        Assert.Equal(eligible.Values.Sum(n => Math.Min(n, PlantedWorld.StratumTarget)), funnel.Enrolled);
        Assert.Equal(funnel.Found, funnel.SubscribersHidden + funnel.OverSubscriberCap + funnel.FormatFull + funnel.Enrolled);

        var o = funnel.Outcomes;
        Assert.Equal(new OutcomeCountsDto(truth.Count(p => p.Success && !p.Missing), truth.Count(p => !p.Success && !p.Missing),
            truth.Count(p => p.Missing), 0, 0, 0, 0), o);
        Assert.Equal(funnel.Enrolled, o.Success + o.Failure + o.Missing);
    }

    public static void RowsMatchTruth(PlantedRunFixture run)
    {
        var truth = run.EnrolledTruth();
        Assert.Equal(6, run.Page.Formats.Count);
        foreach (var row in run.Page.Formats)
        {
            var settled = truth[row.Key].Where(p => !p.Missing).ToList();
            Assert.Equal(settled.Count, row.Rates.Headline.N);
            Assert.Equal(settled.Count(p => p.Success), row.Rates.Headline.Successes);
            Assert.Equal(truth[row.Key].Count(), row.Rates.WorstCase.N);
        }
    }
}
