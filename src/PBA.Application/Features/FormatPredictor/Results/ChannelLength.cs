namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// Shorts or long videos by the channel's own settled videos (plan 4.7 view b): more than half likely Shorts
/// is Shorts, more than half long is Long, an exact half is Mixed, mostly unknown is Unknown. A channel with
/// no window videos is PostedNothing, so this view keeps every failure.
/// </summary>
public enum ChannelLength
{
    Shorts,
    Long,
    Mixed,
    Unknown,
    PostedNothing,
}
