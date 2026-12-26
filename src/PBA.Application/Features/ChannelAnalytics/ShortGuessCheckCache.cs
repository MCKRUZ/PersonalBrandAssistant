using PBA.Application.Features.ChannelAnalytics.Dtos;

namespace PBA.Application.Features.ChannelAnalytics;

/// <summary>
/// The last good Short-guess check, kept for <see cref="Fresh"/> so a reload or a polling tab can't spend the owner's
/// Google quota again (about 45 units a check). It is kept with the uploads list it was made from, so a reconnected
/// channel is checked afresh. One check runs at a time. Registered as a singleton.
/// </summary>
public sealed class ShortGuessCheckCache
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    internal SemaphoreSlim Gate { get; } = new(1, 1);

    internal (string UploadsPlaylistId, ShortGuessCheckDto Check)? Last { get; set; }
}
