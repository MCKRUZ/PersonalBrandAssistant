using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Api.Tests.Endpoints;

// The page talks to these six routes only. The check has to stay blind over the wire too: an LLM field in any
// reply before close would let the owner see the answer they are meant to judge independently.
public class FormatPredictorLabelCheckEndpointsTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task LabelCheck_StartAnswerCloseAndRead_WorksEndToEndAndStaysBlind()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync("/api/format-predictor/label-check", null)).StatusCode);
        await SeedAsync(channels: 3);

        var start = await _client.PostAsync("/api/format-predictor/label-check", null);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var id = (await JsonAsync(start)).GetProperty("id").GetGuid();

        var items = await _client.GetAsync($"/api/format-predictor/label-check/{id}/items");
        var itemsBody = await items.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, items.StatusCode);
        Assert.DoesNotContain("llm", itemsBody, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, JsonDocument.Parse(itemsBody).RootElement.GetProperty("items").GetArrayLength());

        var bad = await _client.PutAsJsonAsync($"/api/format-predictor/label-check/{id}/items/1",
            new { formatKey = "nope", storyType = "Explainer" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"/api/format-predictor/label-check/{id}/close", null)).StatusCode);

        for (var position = 1; position <= 3; position++)
        {
            var put = await _client.PutAsJsonAsync($"/api/format-predictor/label-check/{id}/items/{position}",
                new { formatKey = "fx-alpha", storyType = "Explainer" });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        var open = await JsonAsync(await _client.GetAsync($"/api/format-predictor/label-check/{id}/result"));
        Assert.Equal(JsonValueKind.Null, open.GetProperty("format").ValueKind);
        Assert.Equal(JsonValueKind.Null, open.GetProperty("gate").ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync($"/api/format-predictor/label-check/{id}/close", null)).StatusCode);
        var closed = await JsonAsync(await _client.GetAsync($"/api/format-predictor/label-check/{id}/result"));
        Assert.Equal("NotOnRealData", closed.GetProperty("gate").GetString());
        Assert.Equal(1.0, closed.GetProperty("format").GetProperty("rate").GetDouble());

        var list = await JsonAsync(await _client.GetAsync("/api/format-predictor/label-check"));
        Assert.Equal(id, list[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Items_UnknownSample_Returns404()
    {
        var response = await _client.GetAsync($"/api/format-predictor/label-check/{Guid.NewGuid()}/items");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Answer_BadPosition_IsRejectedByTheValidator()
    {
        var response = await _client.PutAsJsonAsync($"/api/format-predictor/label-check/{Guid.NewGuid()}/items/0",
            new { formatKey = "fx-alpha", storyType = "Explainer" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task SeedAsync(int channels)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTimeOffset.UtcNow;
        var format = new FormatDefinition { Key = "fx-alpha", Name = "Alpha", Description = "test", IsActive = true, CreatedAt = now };
        db.FormatDefinitions.Add(format);
        db.LabellerVersionRecords.Add(new LabellerVersionRecord
        {
            Source = DataSource.Fixture, LabellerVersion = "v1", PromptHash = "h", CreatedAt = now, FormatIds = [format.Id],
        });
        for (var i = 0; i < channels; i++)
        {
            var channel = new CohortChannel
            {
                ChannelId = $"FIXTURE_UCAPI{i}", StratumFormatId = format.Id, Status = CohortStatus.Enrolled,
                FirstFoundAt = now, Source = DataSource.Fixture,
            };
            var video = new CohortVideo { VideoId = $"FIXTURE_VAPI{i}", CohortChannelId = channel.Id, FirstSeenAt = now, Source = DataSource.Fixture };
            db.CohortChannels.Add(channel);
            db.CohortVideos.Add(video);
            db.CohortVideoText.Add(new CohortVideoText { CohortVideoId = video.Id, Title = $"Title {i}", RefreshedAt = now, Source = DataSource.Fixture });
            db.VideoLabels.Add(new VideoLabel
            {
                CohortVideoId = video.Id, LabellerVersion = "v1", RequestedModel = "fixture", PromptHash = "h", FirstAttemptAt = now,
                LabelledAt = now, FormatDefinitionId = format.Id, StoryType = StoryType.Explainer, Source = DataSource.Fixture,
            });
        }

        await db.SaveChangesAsync();
    }
}
