namespace PBA.Domain.Enums;

/// <summary>
/// How a video's day-7 or day-14 result was settled. There is no pending member: a day that has not
/// resolved has no outcome row. Stored as int; values are pinned by <c>StoredEnumValuesTests</c>.
/// </summary>
public enum ReadingStatus
{
    OnTime = 0,
    Late = 1,
    Missing = 2
}
