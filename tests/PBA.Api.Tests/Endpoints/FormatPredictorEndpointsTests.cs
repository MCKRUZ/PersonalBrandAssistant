using System.Net;
using System.Text.Json;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using Xunit;

namespace PBA.Api.Tests.Endpoints;

public class FormatPredictorEndpointsTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task StatusEndpoint_Returns200_WithOwnDataLabel()
    {
        var response = await _client.GetAsync("/api/format-predictor/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal(GetFormatPredictorStatus.CountsLabel, root.GetProperty("countsLabel").GetString());
        var flags = root.GetProperty("flags");
        Assert.False(flags.GetProperty("enabled").GetBoolean());
        Assert.Equal("Fixture", flags.GetProperty("activeSource").GetString());
        Assert.False(flags.GetProperty("approvalReferenceSet").GetBoolean());
        Assert.Equal(3, root.GetProperty("quota").GetProperty("buckets").GetArrayLength());
        var tracking = root.GetProperty("tracking");
        Assert.Equal(6, tracking.GetProperty("outcomes").GetArrayLength());
        Assert.Equal(JsonValueKind.Object, tracking.GetProperty("existenceBacklog").ValueKind);
        Assert.Equal(0, root.GetProperty("strata")[0].GetProperty("enrolledThenVanished").GetInt32());
        Assert.DoesNotContain("\"approvalReference\"", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResultsEndpoint_Returns200_LabelledAsOurs()
    {
        var response = await _client.GetAsync("/api/format-predictor/results?level=10000&epoch=2026-11-16");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(ResultsWording.Ours, root.GetProperty("wording").GetString());
        Assert.True(root.GetProperty("synthetic").GetBoolean());
        Assert.Equal("2026-11-16", root.GetProperty("epoch").GetString());
        Assert.Equal("ours", root.GetProperty("b0").GetProperty("headline").GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("formats").ValueKind);
    }

    // The web page reads these names and these enum strings; a rename or a numeric enum would blank the section.
    [Fact]
    public async Task ModelsEndpoint_Returns200_WithTheNamesAndEnumTextThePageReads()
    {
        var response = await _client.GetAsync("/api/format-predictor/models");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal("ours", root.GetProperty("source").GetString());
        Assert.True(root.GetProperty("synthetic").GetBoolean());
        Assert.Equal("Collecting", root.GetProperty("stage").GetString());
        Assert.Equal("B1", root.GetProperty("inUse").GetString());
        Assert.Equal(10_000, root.GetProperty("headlineLevel").GetInt64());
        var gate = root.GetProperty("gate");
        Assert.Equal("TooFewChannels", gate.GetProperty("block").GetString());
        Assert.False(gate.GetProperty("labelGateApplies").GetBoolean());
        foreach (var name in new[] { "trainingChannels", "trainingNeeded", "successes", "successesNeeded", "withEarlyVideo",
            "withUsableLabel", "labelShare", "labelShareNeeded" })
        {
            Assert.True(gate.TryGetProperty(name, out _), name);
        }
        Assert.Equal(JsonValueKind.Null, root.GetProperty("freeze").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("verdict").ValueKind);
        Assert.Equal(3, root.GetProperty("levels").GetArrayLength());
        Assert.True(root.GetProperty("levels")[0].TryGetProperty("fitted", out _));
        Assert.Equal(4, root.GetProperty("leftOut").GetArrayLength());
        Assert.True(root.GetProperty("leftOut")[0].TryGetProperty("feature", out _));
    }

    [Theory]
    [InlineData("?level=5000")]
    [InlineData("?level=0")]
    [InlineData("?epoch=2026-01-01")]
    [InlineData("?epoch=not-a-date")]
    public async Task ResultsEndpoint_UnknownLevelOrEpoch_Returns400(string query)
    {
        var response = await _client.GetAsync("/api/format-predictor/results" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
