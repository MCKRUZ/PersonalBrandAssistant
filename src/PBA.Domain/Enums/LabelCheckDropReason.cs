namespace PBA.Domain.Enums;

/// <summary>Why a drawn, unanswered hand-check item can no longer be answered. Stored as int; values are pinned by
/// <c>StoredEnumValuesTests</c>.</summary>
public enum LabelCheckDropReason
{
    TitleGone = 0,
    TitleChanged = 1,
    VideoDeleted = 2
}
