using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Tests.FormatPredictor;

internal static class LabellerTestFormats
{
    public static readonly LabelFormat History = new(Guid.Parse("00000000-0000-0000-0000-000000000001"), "history-documentary",
        "History documentary", "Narrated history with archive images.", FormatLength.Long);

    public static readonly LabelFormat Quotes = new(Guid.Parse("00000000-0000-0000-0000-000000000002"), "motivational-quotes",
        "Motivational quotes", "Quotes over stock footage.", FormatLength.LikelyShort);

    public static IReadOnlyList<LabelFormat> Both { get; } = [Quotes, History];

    public static LabelContext Context(int callNumber = 1) =>
        new(Both, VideoLabelPrompt.RenderSystem(Both), "test/model", callNumber);

    public static LabelInput Input(string title = "A title", string videoId = "FIXTURE_v1") =>
        new(videoId, title, 600, false, false, "27");
}
