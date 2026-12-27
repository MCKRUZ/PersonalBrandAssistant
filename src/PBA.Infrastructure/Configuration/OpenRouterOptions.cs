namespace PBA.Infrastructure.Configuration;

public sealed class OpenRouterOptions
{
    public const string SectionName = "OpenRouter";

    public string ApiKey { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = "https://openrouter.ai/api/v1";
    public string Model { get; init; } = "google/gemini-3.8-flash";
    /// <summary>Reply cap. Hidden reasoning counts against it, so 4096 truncated long drafts.</summary>
    public int MaxTokens { get; init; } = 16384;
    public int TimeoutMs { get; init; } = 180_000;
}
