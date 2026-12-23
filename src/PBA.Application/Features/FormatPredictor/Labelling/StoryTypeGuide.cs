using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>
/// The one place the story types are explained. The labelling prompt and the owner's hand-check page both show
/// these meanings and the same precedence rule, so the LLM and the owner judge by the same words (owner decision Q12).
/// </summary>
public static class StoryTypeGuide
{
    public sealed record Entry(StoryType Type, string Name, string Meaning);

    public const string PrecedenceRule =
        "When several fit, pick the first in this order: FictionalStory, TrueStory, ListOrRanking, HowTo, Explainer, Compilation, Other.";

    // Declaration order is the precedence order.
    public static IReadOnlyList<Entry> Entries { get; } =
    [
        new(StoryType.FictionalStory, nameof(StoryType.FictionalStory), "A made-up story with characters and events, told as fiction."),
        new(StoryType.TrueStory, nameof(StoryType.TrueStory), "Real events or real people, told as a story."),
        new(StoryType.ListOrRanking, nameof(StoryType.ListOrRanking), "A countdown, a top-N, or a ranked or numbered list of items."),
        new(StoryType.HowTo, nameof(StoryType.HowTo), "Steps to do, make or fix something."),
        new(StoryType.Explainer, nameof(StoryType.Explainer), "Explains a topic, idea or event without a story arc."),
        new(StoryType.Compilation, nameof(StoryType.Compilation), "A collection of clips, moments or items with no single thread."),
        new(StoryType.Other, nameof(StoryType.Other), "None of the above fits: music, ambience, timers, gameplay with no story, and the like."),
    ];

    private static readonly IReadOnlyDictionary<string, StoryType> ByName =
        Entries.ToDictionary(e => e.Name, e => e.Type, StringComparer.OrdinalIgnoreCase);

    /// <summary>Exact names only, ignoring case. Numbers ("3") and combined values ("Explainer,HowTo") are not
    /// names, which Enum.TryParse would accept.</summary>
    public static bool TryParse(string? name, out StoryType type)
    {
        type = default;
        return name is not null && ByName.TryGetValue(name.Trim(), out type);
    }
}
