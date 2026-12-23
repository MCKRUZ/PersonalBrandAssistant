using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>Owner decision Q13: each field judged on its own. An LLM failure (exhausted label) disagrees on both.</summary>
internal static class LabelCheckScoring
{
    public static bool FormatAgrees(LabelCheckItem i) => !i.LlmFailed
        && (i.LlmIsNoneOfThese ? i.OwnerIsNoneOfThese : !i.OwnerIsNoneOfThese && i.LlmFormatDefinitionId == i.OwnerFormatDefinitionId);

    public static bool StoryAgrees(LabelCheckItem i) => !i.LlmFailed && i.LlmStoryType == i.OwnerStoryType;
}
