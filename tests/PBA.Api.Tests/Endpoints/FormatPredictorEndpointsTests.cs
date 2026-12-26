using System.Net;
using System.Text.Json;
using PBA.Application.Features.FormatPredictor.Queries;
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
}
