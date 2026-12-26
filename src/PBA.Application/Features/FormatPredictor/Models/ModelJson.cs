using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// One JSON shape for every slice 7 column (feature records, fitted models, outcome settings, verdict figures). Enums
/// are written as their stored numbers, which never change (StoredEnumValuesTests).
/// </summary>
public static class ModelJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Read<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidOperationException($"Stored {typeof(T).Name} is empty.");

    /// <summary>Lower-case hex SHA-256 of the text, to show two stored settings are the same.</summary>
    public static string Hash(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}
