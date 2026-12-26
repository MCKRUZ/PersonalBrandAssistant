using System.Text.Json;
using System.Text.Json.Serialization;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Reads the format seed list from the copy of format-definitions.json in the output directory. A malformed
/// file throws, including a misspelt or unknown property, rather than seeding a partial list.
/// </summary>
public sealed class JsonFormatDefinitionSource : IFormatDefinitionSource
{
    public static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "Data", "Seed", "format-definitions.json");

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public IReadOnlyList<FormatDefinitionSeed> Load()
    {
        using var stream = File.OpenRead(FilePath);
        var file = JsonSerializer.Deserialize<FormatDefinitionFile>(stream, SerializerOptions);
        return file?.Formats ?? throw new InvalidOperationException($"Format seed file {FilePath} has no formats array.");
    }

    private sealed record FormatDefinitionFile(IReadOnlyList<FormatDefinitionSeed>? Formats);
}
