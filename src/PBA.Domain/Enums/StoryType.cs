namespace PBA.Domain.Enums;

/// <summary>
/// Our story-type tag for a video (owner question Q12). When several fit, the first in declaration order wins;
/// the prompt and the hand-check page state the same rule. Stored as int; values are pinned by
/// <c>StoredEnumValuesTests</c>.
/// </summary>
public enum StoryType
{
    FictionalStory = 0,
    TrueStory = 1,
    ListOrRanking = 2,
    HowTo = 3,
    Explainer = 4,
    Compilation = 5,
    Other = 6
}
