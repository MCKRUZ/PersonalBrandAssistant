namespace PBA.Application.Common.Interfaces;

/// <summary>What a <see cref="PublicChannelErrorCodes"/> code makes the collector do.</summary>
public enum PublicChannelErrorCategory
{
    /// <summary>Stops the whole pass; the later steps don't run.</summary>
    StopPass,

    /// <summary>Ends this step's remaining calls; every unanswered item counts failed, never missing.</summary>
    StopStep,

    /// <summary>The pass is refused before any step runs.</summary>
    Refuse,

    /// <summary>The one item asked about is handled as missing.</summary>
    NotFound,

    /// <summary>The call is retried once; a batch that fails again is halved to isolate the bad ID.</summary>
    RetryThenSplit,
}
