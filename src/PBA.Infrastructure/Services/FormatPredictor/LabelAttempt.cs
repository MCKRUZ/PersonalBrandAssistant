using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

public enum LabelAttemptKind
{
    Labelled,
    Rejected,
    CallFailed
}

/// <summary>One labelling call's outcome. Codes are short fixed strings, never model text or an exception message,
/// because they are stored and logged.</summary>
public sealed record LabelAttempt(LabelAttemptKind Kind, Guid? FormatId, bool IsNoneOfThese, StoryType? StoryType, string? Code)
{
    public const string NotJson = "NotJson";
    public const string UnknownFormat = "UnknownFormat";
    public const string UnknownStoryType = "UnknownStoryType";
    public const string Timeout = "Timeout";
    public const string HttpFailure = "HttpFailure";
    public const string Refused = "Refused";
    public const string Unexpected = "Unexpected";

    public static LabelAttempt Labelled(Guid? formatId, StoryType storyType) =>
        new(LabelAttemptKind.Labelled, formatId, formatId is null, storyType, null);

    public static LabelAttempt Rejected(string code) => new(LabelAttemptKind.Rejected, null, false, null, code);

    public static LabelAttempt CallFailed(string code) => new(LabelAttemptKind.CallFailed, null, false, null, code);

    /// <summary>A fixed code for a thrown call. The exception's message is never used: a provider's error can
    /// quote the input, which is the title.</summary>
    public static string CodeFor(Exception ex) => ex switch
    {
        TimeoutException or TaskCanceledException => Timeout,
        HttpRequestException => HttpFailure,
        InvalidOperationException => Refused,
        _ => Unexpected,
    };
}
