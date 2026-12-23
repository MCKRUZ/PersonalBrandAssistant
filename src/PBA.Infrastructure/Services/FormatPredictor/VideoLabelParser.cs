using System.Text.Json;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Reads the labeller's reply. Takes the first {...} object (so code fences and leading prose are tolerated) and
/// accepts only a listed format key or "none", and a story type by exact name. Model output is untrusted: anything
/// else is a rejection with a fixed code, and no part of the reply is kept.
/// </summary>
public static class VideoLabelParser
{
    public static LabelAttempt Parse(string? reply, IReadOnlyList<LabelFormat> formats)
    {
        var json = reply is null ? null : FirstObject(reply);
        if (json is null)
        {
            return LabelAttempt.Rejected(LabelAttempt.NotJson);
        }

        string? format;
        string? storyType;
        try
        {
            using var doc = JsonDocument.Parse(json);
            format = StringProperty(doc.RootElement, "format");
            storyType = StringProperty(doc.RootElement, "storyType");
        }
        catch (JsonException)
        {
            return LabelAttempt.Rejected(LabelAttempt.NotJson);
        }

        if (!TryFormat(format, formats, out var formatId))
        {
            return LabelAttempt.Rejected(LabelAttempt.UnknownFormat);
        }

        return StoryTypeGuide.TryParse(storyType, out var type)
            ? LabelAttempt.Labelled(formatId, type)
            : LabelAttempt.Rejected(LabelAttempt.UnknownStoryType);
    }

    private static bool TryFormat(string? key, IReadOnlyList<LabelFormat> formats, out Guid? formatId)
    {
        formatId = null;
        if (key is null)
        {
            return false;
        }

        if (string.Equals(key.Trim(), VideoLabelPrompt.NoneKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var match = formats.FirstOrDefault(f => string.Equals(f.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
        formatId = match?.Id;
        return match is not null;
    }

    private static string? StringProperty(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
            }
        }

        return null;
    }

    // The first balanced object, ignoring braces inside strings.
    private static string? FirstObject(string text)
    {
        var start = text.IndexOf('{');
        if (start < 0)
        {
            return null;
        }

        var (depth, inString, escaped) = (0, false, false);
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                (escaped, inString) = escaped ? (false, true) : (c == '\\', c != '"');
                continue;
            }

            depth += c == '{' ? 1 : c == '}' ? -1 : 0;
            inString = c == '"';
            if (depth == 0)
            {
                return text[start..(i + 1)];
            }
        }

        return null;
    }
}
