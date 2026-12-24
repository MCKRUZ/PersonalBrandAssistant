using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using Xunit.Abstractions;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// The one live call before YouTube's approval (Q25): the owner's own channel only, run by hand on his machine with
/// the key set for one test process (plan slice 6, section 6.0). It stores nothing in the app or the repository; its
/// summary goes to the temp folder, and only its yes/no answers go into the pull request.
/// </summary>
[Trait("Category", "LiveOwnChannel")]
public sealed class OwnChannelLiveCheck(ITestOutputHelper output)
{
    [LiveOwnChannelFact]
    public async Task OwnChannel_AnswersTheSliceSixQuestions()
    {
        var key = Environment.GetEnvironmentVariable(LiveOwnChannelFactAttribute.KeyVariable)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var runner = new OwnChannelCheckRunner(
            k => YouTubePublicChannelDataSource.CreateService(k, null, YouTubePublicChannelDataSource.DefaultTimeout),
            key, Path.GetTempPath());

        var result = await runner.RunAsync(timeout.Token);

        output.WriteLine($"Summary written to {result.SummaryPath}");
        Assert.True(result.CallsPerBucket["Shared"] < OwnChannelCheckRunner.SharedUnitCeiling,
            "The check spent more shared units than the plan allows.");
        Assert.True(result.Surprises.Count == 0,
            "Some answers differ from what the code assumes: " + string.Join("; ", result.Surprises));
    }
}
