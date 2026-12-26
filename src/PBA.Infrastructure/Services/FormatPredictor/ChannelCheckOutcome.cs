namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>The result of <see cref="ChannelVanishRule.ApplyAsync"/> for one channel.</summary>
public enum ChannelCheckOutcome
{
    Seen = 0,
    MissNotCounted = 1,
    MissCounted = 2,
    Vanished = 3,

    // Nothing was applied and no miss counted; the check day stays unset, so the next run retries.
    SaveFailed = 4
}
