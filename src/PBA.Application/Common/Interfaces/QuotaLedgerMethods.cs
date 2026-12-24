namespace PBA.Application.Common.Interfaces;

/// <summary>The method names the meter writes on ledger rows, so the status report reads the same names.</summary>
public static class QuotaLedgerMethods
{
    public const string Search = "search.list";
    public const string Channels = "channels.list";
    public const string Uploads = "playlistItems.list";
    public const string VideoStats = "videos.batchGetStats";
    public const string VideoDetails = "videos.list";
}
