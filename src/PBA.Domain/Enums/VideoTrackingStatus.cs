namespace PBA.Domain.Enums;

/// <summary>
/// A tracked video's state. Finished = its day-14 outcome row exists. Vanished = two counted misses or its
/// channel vanished; never read again. Stored as int; values pinned by <c>StoredEnumValuesTests</c>.
/// </summary>
public enum VideoTrackingStatus
{
    Tracking = 0,
    Finished = 1,
    Vanished = 2
}
